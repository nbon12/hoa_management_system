# Contract: Violations

Responses are `no-store`. Errors use `{ code, message, errors? }`.

| Refusal | Status |
|---|---|
| Not permitted, unknown community, or a violation or photo that isn't in it: `FORBIDDEN` | 403 |
| A resident opens a violation or photo that isn't at one of their homes, or doesn't exist: `PROPERTY_ACCESS_DENIED` | 403 |
| Writing in an archived community: `COMMUNITY_ARCHIVED`. Recording in one that isn't Active yet: `COMMUNITY_NOT_ACTIVE` | 409 |
| Recording at a retired home: `HOME_RETIRED` | 409 |
| Anything but reopening on a closed violation: `VIOLATION_CLOSED` | 409 |
| Changed since it was opened, or reopening one that is open: `VIOLATION_CHANGED` | 409 |
| A field or file is wrong: `VALIDATION_ERROR` with `errors[].field` and `.message` | 422 |
| Too many writes: `RATE_LIMITED` | 429 |
| Storage has no such photo any more: `PHOTO_UNAVAILABLE` | 404 |
| Photos can't be stored now: `STORAGE_UNAVAILABLE` | 503 |

## For managers and board members

All routes start with `/api/v1/communities/{communityId}/violations`. Reading needs `ViewViolations`, writing `ManageViolations`.

| Route | Body and query | Answer |
|---|---|---|
| `GET /` | `search` (100 characters); `filter` = `open` (default), `overdue`, `saysFixed`, `closed`, `all`; `sort` = `fixBy` (default), `title`, `home`; `dir` = `asc` (default) or `desc`; `limit` (default 25, at most 100); `offset` | `{ items: ViolationRow[], total, limit, offset, counts: { open, overdue, saysFixed, closed, all }, timeZoneId }` |
| `POST /` | Form data: `id`, `homeId`, `category`, `title`, `ruleCited`, `description`, `fixBy`, and up to 10 files named `photos` | 201 `Violation` |
| `GET /{id}` | | `Violation` |
| `POST /{id}/messages` | `{ id, message }` | `Violation` |
| `POST /{id}/fix-by` | `{ fixBy, note?, version }` | `Violation` |
| `POST /{id}/close` | `{ note?, version }` | `Violation` |
| `POST /{id}/reopen` | `{ fixBy, reason, version }` | `Violation` |
| `GET /{id}/photos/{photoId}` | | The image, with its own content type and `nosniff` |

- `id` in a body is a GUID the app makes when the form opens: sending the same thing twice adds it once.
- Dates are `yyyy-MM-dd`, community days. `version` is the one that was opened.
- `ViolationRow`: `{ id, title, category, address, ownerName, status, overdue, ownerSaysFixed, fixBy, recordedOn, lastEntry: { kind, at } | null }`. `status` is `open` or `closed`.
- `Violation`: `{ id, version, title, category, ruleCited, description, address, ownerName, status, overdue, ownerSaysFixed, fixBy, recordedOn, closedOn, canManage, entries: Entry[], photos: Photo[], timeZoneId }`.
- `Entry`, newest first: `{ id, kind, authorName, at, text, previousFixBy, fixBy, saysFixed, email }`. `kind` is `recorded`, `message`, `fixByChanged`, `closed`, `reopened` or `replied`. `email` is `sent`, `waiting`, `failed` or `noAddress`, and null for a reply.
- `Photo`, oldest first: `{ id, entryId, addedBy, at }`.

## For residents

| Route | Body and query | Answer |
|---|---|---|
| `GET /api/v1/community/violations` | As before: `status`, `category`, `limit`, `offset` | The selected home's. Open ones first, newest first. Gains `openCount`, `closedCount` and, per item, `ruleCited` and `overdue` |
| `GET /api/v1/community/violations/{id}` | | `Violation` of any home the caller is linked to. `email` is always null and `canManage` false |
| `POST /api/v1/community/violations/{id}/replies` | Form data: `id`, `message`, `fixed` (`true` or `false`), and up to 5 files named `photos` | 201 `Violation` |
| `GET /api/v1/community/violations/{id}/photos/{photoId}` | | The image |
