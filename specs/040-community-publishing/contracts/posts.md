# Contract: Posts

## For editors

All routes start with `/api/v1/communities/{communityId}/posts`. They need a signed-in user with `ManagePosts` in the community. Responses are `no-store`. Errors use `{ code, message, errors? }`.

| Refusal | Status |
|---|---|
| Not permitted, unknown community, or a post that isn't in it or was removed: `FORBIDDEN` | 403 |
| Writing in an archived community: `COMMUNITY_ARCHIVED` | 409 |
| Changed since it was opened: `POST_CHANGED` | 409 |
| The community's time zone is no longer the `timeZoneId` that came with the times: `TIME_ZONE_CHANGED` | 409 |
| The eleventh emailed post in 24 hours: `POST_EMAIL_LIMIT` | 409 |
| A field is wrong: `VALIDATION_ERROR` with `errors[].field` and `.message` | 422 |
| Too many writes: `RATE_LIMITED` | 429 |

| Route | Body and query | Answer |
|---|---|---|
| `GET /` | `search` (100 characters); `filter` = `all` (default), `published`, `scheduled`, `draft`; `sort` = `date` (default) or `title`; `dir` = `desc` (default) or `asc`; `limit` (default 25, at most 100); `offset` | `{ items: PostRow[], total, limit, offset, counts: { all, published, scheduled, draft }, timeZoneId }` |
| `GET /options` | | `{ timeZoneId, announcementRecipients, eventRecipients }`: how many residents an email of each kind would go to now |
| `POST /announcements` | `AnnouncementInput` | 201 `Announcement` |
| `GET /announcements/{id}` | | `Announcement` |
| `PUT /announcements/{id}` | `AnnouncementInput` with `version` | `Announcement` |
| `DELETE /announcements/{id}` | | `{ notified }`: how many people who were going get an email. Always 0 for an announcement. Repeating it answers 403, like any removed post |
| `POST /events`, `GET`, `PUT`, `DELETE /events/{id}` | `EventInput` | The same with `Event` |
| `GET /events/{id}/going` | `limit` (default 25, at most 100), `offset` | `{ items: [{ name, address }], total, limit, offset }` |
| `POST /{id}/emails` | `{}` | `{ total, sent, failed, remaining }`. Sends the waiting emails of one post for a few seconds. The numbers are for the whole post. The open app repeats it until `remaining` is 0 |

- `PostRow`: `{ id, kind, title, status, date, publishAt, pinned, going }`. `kind` is `announcement` or `event`. `status` is `draft`, `scheduled` or `published`. `date` is an event's start, an announcement's publishing time, or for a draft announcement its last change. `going` is null unless the event asks for answers, or did and has some.
- `AnnouncementInput`: `{ title, body, category, pinned, publish, publishAt?, emailResidents, version?, id?, timeZoneId? }`. `id` is a GUID the app makes when the form opens: sending the same new post twice adds it once.
- `EventInput`: `{ title, startsAt, category, location, description?, rsvpEnabled, publish, publishAt?, emailResidents, version?, id?, timeZoneId? }`.
- `timeZoneId` is the zone the form showed. Without it, times are read in the community's current zone.
- `publish` is `draft`, `now` or `at`. `publishAt` is needed for `at`. Both are ignored for a post that is already published. So is `emailResidents`, except that until the emails are queued, leaving it false or sending `draft` calls them off.
- `startsAt` and `publishAt` are community-local, `yyyy-MM-ddTHH:mm`.
- `Announcement` and `Event`: the same fields, with `id`, `status`, `version`, `authorName`, `emailResidents`, `publishAt` and `startsAt` in community-local form, `publishedAt` as a moment, `timeZoneId`, and `emailedCount` (how many it was queued for, null if nobody was asked to be). An `Event` also has `eventDate` (the moment it starts), `going`, and after a change `notified`. Reading one post also gives `emails`: `{ total, sent, failed, remaining }`, or null.

## For residents

| Route | Change |
|---|---|
| `GET /api/v1/community/announcements` | Published only. Pinned first, then newest. Each gains `timeZoneId` |
| `GET /api/v1/community/announcements/{id}` | 404 unless published |
| `GET /api/v1/community/events` | Published only. Each event gains `timeZoneId` and `attending` (true, false, or null for no answer). `rsvpCount` is counted from answers |
| `POST /api/v1/community/events/{id}/rsvp` | `{ attending }`. 404 unless published; 409 `RSVP_CLOSED` if it doesn't ask for answers or has started |
| `GET /api/v1/dashboard` | Published only. Its events and pinned announcement gain `timeZoneId` |

## The job

`POST /api/v1/community/jobs/send-posts` with `X-Scheduler-Secret` (401 without it). Queues the emails of scheduled posts whose time has come, then sends waiting post emails for up to two minutes. Answers `{ posts, sent, remaining }`. Safe to repeat.
