# Feature Specification: Announcements and Events

**Feature Branch**: `040-community-publishing`
**Created**: 2027-01-01
**Status**: Draft
**Input**: MVP chunk M06, issue [#436](https://github.com/nbon12/hoa_management_system/issues/436): "Announcements and events: create, edit and publish".

## Context

Residents can read announcements and a calendar, but only seed code can put anything in them. This feature gives the people who run a community one page, **Announcements and events**, to write, schedule, publish, change and remove both, to email residents about them, and to see who is coming to an event. It also makes the resident pages tell the truth about what was posted: the right day and hour, every month, and a working way to answer an invitation.

## Terms

- **Post**: an announcement or an event of one community.
- **Status**: a post is a **draft** (no publishing time), **scheduled** (its publishing time is in the future) or **published** (its publishing time has come). The status follows from the clock. Nothing has to run for a scheduled post to appear.
- **Editor**: in this spec, an effective Community Manager or Board Member of the community.
- **Resident**: a person whose account is linked to a current home of the community.
- **Going**: a resident who answered "Going" to an event and is still a resident.
- **Community time**: the time zone in the community's settings. Every date and time a person types or reads here is in it.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Write and publish announcements (Priority: P1)

As an editor, I write an announcement and publish it now, at a time I choose, or keep it as a draft. I can pin it, correct it, and remove it.

**Why this priority**: telling residents something is the most common thing a board does, and today nobody can.

**Independent Test**: publish one announcement, schedule a second for tomorrow and save a third as a draft. A resident of the community sees only the first. A day later they see the second too. A resident of another community never sees any of them.

**Acceptance Scenarios**:

1. **Given** I am a Community Manager or a Board Member, **When** I write a title and a message and choose "Publish", **Then** the residents of that community see it at once with my name and role, and residents of every other community don't, neither in their list nor by its address.
2. **Given** I choose a date and time tomorrow and "Schedule", **When** a resident opens Announcements, the dashboard or the announcement's own address before that time, **Then** nothing about it is there. **When** the time comes, **Then** it is there, with no one doing anything.
3. **Given** I choose "Save as draft", **When** a resident looks, **Then** it is never there. **When** I open the draft, finish it and publish it, **Then** it is.
4. **Given** I am a resident, an Accountant, a Company Administrator, or an editor of another community, **When** I list, read, create, change or remove this community's posts, **Then** I am refused with 403 `FORBIDDEN` and nothing changes. **When** an editor uses their own community's address with the id of another community's post, **Then** they get the same refusal.
5. **Given** a published announcement, **When** I change its message, category or pin and save, **Then** residents see the new version, and its publishing time and author don't change.
6. **Given** two pinned announcements and a newer one that isn't pinned, **When** a resident opens Announcements, **Then** the pinned ones are first, newest first, and the rest follow, newest first. Their dashboard shows the newest pinned one.
7. **Given** I opened an announcement and somebody else then changed it, **When** I save, **Then** it is refused with `POST_CHANGED`, their change stays, what I typed stays on my screen, and I can reload.
8. **Given** an announcement, **When** I choose "Remove", **Then** I'm told what happens. **When** I confirm, **Then** it is gone from the residents' pages and from my list, and its own address answers 404 to residents.
9. **Given** the title is empty or over 150 characters, the message is empty or over 5,000, or the publishing time is missing, past or more than a year away, **When** I save, **Then** nothing is saved and each problem is named at its field. A draft needs only a title.
10. **Given** a community with published, scheduled and draft posts of both kinds, **When** I open Announcements and events, **Then** I see 25 a page, the filters All, Published, Scheduled and Drafts with their counts, a search by title, and sorting by title and date, and each row says what it is, its status and its date.
11. **Given** an archived community, **When** an editor tries to change a post, **Then** it is refused with `COMMUNITY_ARCHIVED`.

---

### User Story 2 - Put events on the calendar (Priority: P1)

As an editor, I add an event with a start, a place and details, and residents find it on the right day of their calendar.

**Independent Test**: add an event at 7:00 PM community time on the last day of next month. A resident finds it on that day, at 7:00 PM, in the month view and in the timeline.

**Acceptance Scenarios**:

1. **Given** I fill in a title, a start, a category and a place, **When** I choose "Publish", **Then** it is on the calendar of that community's residents, on the day and hour I typed in community time, and on nobody else's.
2. **Given** an event that is a draft or scheduled, **When** a resident opens the calendar or the dashboard, **Then** it isn't there until its publishing time, **and when** they try to answer it, they get 404.
3. **Given** an event that starts in the past, or one that would be published after it starts, **When** I save, **Then** it is refused at that field and nothing is saved. Correcting the title of an event that is over is allowed.
4. **Given** an event at 11:30 PM on January 31 community time, **When** a resident opens the calendar, **Then** it is on January 31, whatever time zone their device is in.
5. **Given** events in any month of any year, **When** a resident switches to the timeline, **Then** every coming event is listed under its own month and year.

---

### User Story 3 - Email residents (Priority: P2)

As an editor, I tick "Also email it to residents" so that those who don't open the app hear about it too.

**Independent Test**: publish an announcement with the email to a community with two residents and one resident elsewhere. Each of the two gets one email, and the third gets none.

**Acceptance Scenarios**:

1. **Given** the email box, **When** I look at it, **Then** it says how many residents would get the email. **When** I choose "Publish" with it ticked, **Then** I'm asked to confirm with that number before anything is sent.
2. **Given** I confirm, **When** the announcement is published, **Then** each resident of the community gets exactly one email with the community's name, the title, the message and a link, even with two homes there, and nobody else gets one. **When** the same request is sent again, **Then** nobody gets a second one.
3. **Given** a scheduled post with the email ticked, **When** its time hasn't come, **Then** no email is sent. **When** it has, **Then** the next run of the job sends each resident one, and the run after that sends none.
4. **Given** a post with the email ticked is a draft, or is removed before its time, or its community was archived, **When** the job runs, **Then** nobody is emailed.
5. **Given** a post is removed while its emails are still going out, **When** sending goes on, **Then** the ones not sent yet aren't.
6. **Given** a resident doesn't want these emails, **When** a post is emailed, **Then** they aren't sent one and aren't counted. (Chunk M09 adds the setting. This feature adds the question it answers.)
7. **Given** ten posts of a community were emailed within a day, **When** I publish or schedule another with the email in the same day, **Then** it is refused with `POST_EMAIL_LIMIT`, and I can publish it without the email.
8. **Given** I send the job's request without the scheduler's secret, **Then** it is refused with 401 and nothing is sent.

---

### User Story 4 - See who is coming (Priority: P2)

As an editor, I ask residents if they're coming, and I see how many and who. As a resident, I answer, and I hear if the event changes.

**Independent Test**: publish an event that asks for answers. Two residents answer "Going" and one then changes to "Not going". The editor sees one going, by name and home.

**Acceptance Scenarios**:

1. **Given** an event that asks for answers, **When** a resident chooses "Going" or "Not going" on the calendar, **Then** their answer is saved and shown when they come back, and they can change it until the event starts.
2. **Given** several residents answered, **When** an editor opens the event, **Then** they see how many are going, and the name and home address of each.
3. **Given** two residents answer at the same moment, or one resident sends the same answer twice, **Then** each person is counted once.
4. **Given** an event that doesn't ask for answers, or has started, **When** a resident answers, **Then** it is refused with `RSVP_CLOSED`.
5. **Given** people are going to a published event that hasn't started, **When** an editor changes its start or place, **Then** each of them gets one email with the new time and place. **When** only the details change, **Then** nobody is emailed.
6. **Given** people are going to a published event that hasn't started, **When** an editor removes it, **Then** it leaves the calendar and each of them gets one email that it won't take place.
7. **Given** a resident who was going is no longer a resident, **Then** they aren't counted, named or emailed.
8. **Given** I am a resident, **When** I ask for the names of who is coming, **Then** I am refused with 403 `FORBIDDEN`. I only see the number.

### Edge Cases

- **A time that a clock change skips** (2:30 AM on the day clocks go forward) is refused at the field. One that happens twice means the second one, in standard time.
- **The community's time zone changes after an event was added**: the event keeps its moment, and is shown in the new zone. Times typed in a form that still shows the old zone are refused, so that nothing moves by accident.
- **A scheduled post is opened after its time came**: it is now published, so its publishing choices are gone. Saving an older copy of the form is refused with `POST_CHANGED` if it was changed, and otherwise saves the text and leaves the publishing time alone.
- **An editor stops asking for answers**: residents can't answer any more. The answers are kept, and the people who are going still hear if the event changes.
- **The community isn't Active yet**: editors can prepare and publish posts. Nobody is emailed, because nobody lives there yet, and posts from that time aren't emailed later.
- **A resident has no email address, or its delivery fails**: the others still get theirs.
- **The mail service is down or over its quota**: the emails wait and are tried again, up to five times each. They say what the post says when they go out, and are dropped once the event has started. After a timeout or a dropped connection an email isn't tried again, because it may have arrived.
- **The email is unticked just after the post came out**: if its emails aren't queued yet, they are called off.
- **The editor leaves the page while emails are going out**: the job sends the rest.
- **The editor is a resident too**: they get the email like everyone else.
- **Markup or links in a message**: shown as the characters that were typed. The email is plain text.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Board mode MUST have a page "Announcements and events", for editors, in place of the "Announcements" placeholder. Others MUST see its menu entry as locked.
- **FR-002**: An announcement MUST have a title (150 characters), a message (5,000), one of the existing categories, and an optional pin. An event MUST have a title, a start, one of the existing categories and a place (200), and optional details (5,000). A draft needs a title, and a draft event also a start.
- **FR-003**: Each post MUST be a draft, scheduled or published, decided from its publishing time and the current time. A publishing time MUST be in the future and at most a year away, and before the event's start.
- **FR-004**: Every resident view (list, single post, dashboard, calendar, answers) MUST leave out drafts, scheduled posts and removed posts.
- **FR-005**: A published post MUST NOT go back to draft or scheduled. It can be changed or removed.
- **FR-006**: A save MUST be refused when the post was changed after it was opened.
- **FR-007**: Removing MUST hide the post and keep the record of it, with who removed it and when.
- **FR-008**: Dates and times MUST be typed, stored from and shown in community time, and the page MUST name the zone.
- **FR-009**: Emails MUST go through the existing outbox, be recorded in the same transaction as the change that causes them, and be sent at most once per person and cause.
- **FR-010**: Emails for a scheduled post MUST go out within 30 minutes of its time, and within a minute when that time is on the hour or half hour. Emails for a post published now MUST start at once, without making the editor wait for all of them.
- **FR-011**: Sending posts to many residents MUST NOT delay receipts, alerts and other single emails.
- **FR-012**: At most 10 posts of a community may be emailed to all its residents in any 24 hours.
- **FR-013**: Who gets a post by email MUST be asked in one place, which follows each person's choice ([spec 043](../043-notification-settings/spec.md)). Emails about a change or cancellation to people who are going are always sent.
- **FR-014**: The number going MUST be counted from the answers of people who are still residents.
- **FR-015**: The resident pages MUST NOT show controls that do nothing (subscribe, read more, likes and comments).

### Key Entities

- **Announcement** and **CalendarEvent** (existing): gain the publishing time, a version, who wrote, changed and removed it, and whether to email it and when that was done.
- **EventRsvp** (existing): one answer per person and event.
- **OutboxMessage** (existing): gains the post it belongs to.

### Constitution Requirements

- **Tenant boundary**: posts are scoped by `CommunityId` in every query. A post of another community is refused like a community that doesn't exist.
- **Authorization**: a new capability, `ManagePosts`, held by effective Community Managers and Board Members, decided by `ICommunityScopeResolver` on every request and again under the community lock for a write. Residents use `ResidentAccess`, as today.
- **API contract**: [`contracts/posts.md`](./contracts/posts.md).
- **Database/runtime**: one additive, forward-only migration. Existing announcements keep their publishing time. Existing events become published at the time they were created.
- **File storage**: none.
- **Security and abuse controls**: `board-writes` limit for editors and `resident-writes` for answers; the daily limit of FR-012; plain text only; the job needs the scheduler's secret.
- **Observability**: each change is logged with the actor, community and post ids, and the names of changed fields, never the text. The job logs counts. No names or addresses in logs.
- **Accessibility**: WCAG 2.1 AA with the shared patterns of spec 037, checked by axe at 390 px and 1360 px.
- **Quality gates**: xUnit with Testcontainers for every endpoint; theories for field rules, roles and time zones; 95% coverage of changed files.
- **Frontend testing**: Karma with Angular Testing Library for services and pages, and Storybook stories per state.
- **Executable & living spec**: each scenario names its test in [`tasks.md`](./tasks.md).
- **Spec independence & parallelism**: depends on 030 and 037, both merged. M09 (043) plugs into FR-013.
- **Autonomous delivery (no human steps)**: none. Every check runs in CI.

## Success Criteria *(mandatory)*

- **SC-001**: With no seed data, an editor publishes an announcement and an event, and a resident of that community reads both, shown by an automated test.
- **SC-002**: No request by anyone but an editor of the community creates, changes, removes or reveals an unpublished post.
- **SC-003**: Publishing with an email to 500 residents answers the editor in under 5 seconds.
- **SC-004**: No resident gets the same post by email twice, whatever is retried.

## Assumptions

- **No clarifying questions were asked** (constitution §14). These are the defaults chosen.
- **Board members publish on their own.** There is no approval step between writing and publishing.
- **Company Administrators can't post.** The screen inventory gives this page to the two roles that run a community day to day, and the chunk asks for managers and board members.
- **An event has a start and no end**, as the existing record and calendar do. Repeating events are left for later.
- **Removing is final on screen.** The row is kept for the record, but there is no "bring back".
- **No email about an edit to an announcement.** An editor who must tell people again writes a new one.
- **Pinning has no limit and no end date.** The dashboard shows the newest pinned one.
- **Residents see how many are going, not who**, because names and addresses of neighbors are shared only by choice (the directory).
- **The fake "subscribe to calendar" controls are removed.** They point to an address that doesn't exist. A real calendar feed is a follow-up issue.
- **Likes and comments are hidden.** No code can create either.
- **Posts aren't deleted with age.**
