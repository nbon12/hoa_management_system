# Feature Specification: Violations

**Feature Branch**: `041-violations-management`
**Created**: 2027-01-01
**Status**: Draft
**Input**: MVP chunk M07, issue [#437](https://github.com/nbon12/hoa_management_system/issues/437): "Violations: record, notify, resolve".

## Context

Residents can see a list of violations at their home, but only seed code can add one, a row can't be opened, and nobody can answer. This feature gives managers a **Violations** page to record a violation with photos, write to the owner, change the date and close it. It gives the home's residents a page per violation, where they see everything that was said and reply with a message or photo. Every step is kept in a history with its author.

## Terms

- **Violation**: something at one home that breaks a community rule and has to be fixed by a date.
- **Status**: a violation is **open** or **closed**. An open one whose fix-by date is before today is also **overdue**. Overdue follows from the calendar. Nothing has to run for it.
- **Manager**: an effective Community Manager of the community.
- **Resident of the home**: a person whose account is linked to that home. In most homes this is the owner.
- **Owner's email**: the address on the home's owner record, which managers keep in Homes.
- **History**: the entries of one violation, oldest step to newest, each with what happened, who did it and when. Entries are never changed or removed.
- **Today**: the current day in the community's time zone.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Record a violation (Priority: P1)

As a manager, I record what I saw at a home, with the rule, photos and a date to fix it by, and the owner is told.

**Why this priority**: without it there is nothing to see, answer or close.

**Independent Test**: a manager records a violation with two photos at one home. The owner gets one email. The violation is in the manager's list and on that home's Violations page, with both photos, and on no other home's.

**Acceptance Scenarios**:

1. **Given** I am a Community Manager, **When** I choose a home, a category, a title, the rule cited, what I saw and a fix-by date, and choose "Record and email the owner", **Then** an open violation is saved for that home, its history starts with "Violation recorded" and my name, and the owner's email address gets exactly one email with the community, the home, the title, the rule, the date and a link.
2. **Given** I add photos, **When** I record the violation, **Then** each is kept in private storage and shown on the violation. **Given** one file isn't a JPG or PNG by its content, is over 10 MB, or is the eleventh, **Then** the whole request is refused at the photos field and nothing is saved, sent or left in storage.
3. **Given** the home is missing or not in this community, a text is missing or too long, or the date is missing, before today or more than a year away, **When** I save, **Then** nothing is saved or sent, and each problem is named at its field.
4. **Given** the same new violation is sent twice, **Then** it is recorded once and the owner gets one email.
5. **Given** the owner record has no email address, **When** I record the violation, **Then** it is saved, and the page says that the owner wasn't emailed and why.
6. **Given** open, overdue and closed violations, **When** I open Violations, **Then** I see the open ones first, 25 a page, soonest date first, with the filters Open, Overdue, Owner says fixed, Closed and All and their counts, a search by title, rule, address and owner, and sorting by title, home and date. Each row shows its status, whether it is overdue, whether the owner says it is fixed, and the last thing that happened.
7. **Given** I am a Board Member, **When** I open Violations, **Then** I can read everything, and there is nothing to change it with. **When** I send a change anyway, **Then** it is refused with 403 `FORBIDDEN`.
8. **Given** I am an Accountant, a Company Administrator, a resident, or a manager of another community, **When** I list, read, record or change this community's violations or open a photo, **Then** I am refused with 403 `FORBIDDEN` and nothing changes. **When** a manager uses their own community's address with the id of another community's violation or photo, **Then** they get the same refusal.
9. **Given** a retired home, **When** I record a violation there, **Then** it is refused with `HOME_RETIRED`. **Given** a community that isn't Active yet, **Then** it is refused with `COMMUNITY_NOT_ACTIVE`, and **given** an archived one, with `COMMUNITY_ARCHIVED`.

---

### User Story 2 - See it and answer (Priority: P1)

As the owner, I open the violation from the email, see what is wrong and what has been said, and reply with a message or a photo.

**Independent Test**: the owner opens the violation, sends a message with one photo and says it is fixed. The manager gets an email and sees the message, the photo and "Owner says fixed". The neighbor can't open any of it.

**Acceptance Scenarios**:

1. **Given** violations at my home and at other homes, **When** I open Violations, **Then** I see only my home's, open ones first. **When** I open one, **Then** I see the category, rule, date, status, photos and the whole history.
2. **Given** a violation at another home, **When** I open it, reply to it or open one of its photos by address, **Then** I am refused with 403, and the answer is the same as for one that doesn't exist.
3. **Given** I have two homes and the email is about the one that isn't selected, **When** I open its link, **Then** I see the violation, with the home's address.
4. **Given** an open violation, **When** I send a message, a photo, or both, **Then** it is added to the history with my name, and each Community Manager gets exactly one email with a link. **When** the same reply is sent again, **Then** it is added once.
5. **Given** I choose "Yes, it is fixed", **When** I send the reply, **Then** the manager's list and the violation say "Owner says fixed", and it stays open until a manager closes it. **When** I later send a reply with "Not yet", **Then** the sign is gone.
6. **Given** a closed violation, **When** I open it, **Then** I see when it was closed and there is no reply form. **When** I send a reply anyway, **Then** it is refused with `VIOLATION_CLOSED`.
7. **Given** a reply with nothing in it, a message over 2,000 characters, more than 5 photos, or a file that isn't a JPG or PNG, **When** I send it, **Then** nothing is saved and the problem is named.
8. **Given** I am no longer a resident of the home, **When** I open the violation or a photo, **Then** I am refused on my next request.

---

### User Story 3 - Follow it through (Priority: P1)

As a manager, I write to the owner, change the date, close the violation when it is fixed, and open it again if it wasn't. The history shows who did what.

**Independent Test**: a manager sends a message, moves the date, closes the violation and opens it again. The history has one entry for each, with the manager's name and time, and the owner got an email for each.

**Acceptance Scenarios**:

1. **Given** an open violation, **When** I send a message, **Then** it is in the history with my name and the owner gets one email with it.
2. **Given** an open violation, **When** I choose another fix-by date, **Then** the history shows the old and the new date, and the owner gets one email with both. **When** the date is before today, more than a year away or the same as before, **Then** it is refused at the field.
3. **Given** an open violation, **When** I choose "Close violation", **Then** I'm told what happens. **When** I confirm, with or without a note, **Then** it is closed with today's date, and the owner gets one email with my note.
4. **Given** a closed violation, **When** I reopen it with a reason and a new date, **Then** it is open again and the owner gets one email with both. Nothing else can be done to a closed violation: it is refused with `VIOLATION_CLOSED`.
5. **Given** a violation that was recorded, closed and reopened by different managers, **When** anybody who may see it opens it, **Then** the history names the author and time of every status change, also after one of them lost their role.
6. **Given** the owner replied, or another manager changed something, after I opened the page, **When** I close it, reopen it or change its date, **Then** it is refused with `VIOLATION_CHANGED`, what I typed stays, and I can reload.
7. **Given** two managers close the same violation at the same moment, **Then** it is closed once, with one history entry and one email.
8. **Given** an email to the owner failed, **When** I open the violation, **Then** the entry says that it couldn't be delivered, and the page points to the owner's email under Homes when it was the last one.

### Edge Cases

- **Fix-by is today**: it isn't overdue until tomorrow in the community.
- **The home gets another owner**: violations belong to the home. The new residents see them, and the previous ones don't any more.
- **The owner's email changes after a violation was recorded**: later emails go to the new address.
- **A home is retired while a violation is open**: it stays in the list and can be closed. Its residents can still read and answer.
- **Violations from before this feature**: they have no rule cited and an empty history. The page says so, and every action works on them.
- **Storage is down**: saving with photos is refused with `STORAGE_UNAVAILABLE`, nothing is saved, and it can be tried again. A photo that can't be read shows as "This photo couldn't be loaded".
- **The email provider is down**: the violation is saved and its history says that the email couldn't be delivered.
- **A manager is also a resident of the home**: they may act as both. Each entry names them.
- **No Community Manager is left**: a reply is saved, and nobody is emailed.
- **Markup or links in a text**: shown as the characters that were typed. Emails are plain text.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Board mode MUST have a page "Violations" for Community Managers and Board Members. Others MUST see its menu entry as locked. Only Community Managers can change anything.
- **FR-002**: A violation MUST have a home, one of the existing categories, a title (150 characters), the rule cited (300), what was seen (2,000) and a fix-by date from today to one year ahead. It can have up to 10 photos.
- **FR-003**: Recording, messages, date changes, closing, reopening and replies MUST each add one history entry with the author's id and name, the time and the text, in the same transaction as the change.
- **FR-004**: The application MUST have no way to change or remove a history entry, and no way to change a status without adding one.
- **FR-005**: Residents MUST only reach violations and photos of homes their account is linked to now, checked on every request.
- **FR-006**: Photos MUST be stored through `IDocumentStorage`, never at a public address. They MUST only be served by the API, after the same check as the violation they belong to, and never be cached.
- **FR-007**: A photo MUST be a JPG or PNG by its content, at most 10 MB, and all photos of one request at most 25 MB. The app MUST make photos smaller before it sends them, which also removes the location a phone stores in them.
- **FR-008**: Emails MUST go through the existing outbox, be recorded in the same transaction as the entry that causes them, and be sent at most once per entry and recipient.
- **FR-009**: The owner MUST be emailed at the owner's email when a violation is recorded, a manager writes, the date changes, and it is closed or reopened. These emails can't be turned off.
- **FR-010**: A reply MUST be emailed to every effective Community Manager of the community, except those who turned this email off ([spec 043](../043-notification-settings/spec.md)).
- **FR-011**: Managers and Board Members MUST see, for each entry that emails the owner, whether the email was sent, is waiting, failed, or had no address. Residents don't.
- **FR-012**: Changing the date, closing and reopening MUST be refused when the violation changed after it was opened.
- **FR-013**: Overdue, and every date here, MUST be decided in the community's time zone.
- **FR-014**: The residents' Violations page MUST NOT show controls that do nothing ("Filter", "Export", "Rules", "Appeal a notice").

### Key Entities

- **Violation** (existing): gains the rule cited and a version.
- **ViolationEvent** (new): one history entry. What happened, author, time, text, the dates before and after, whether the owner says it is fixed, and how many were emailed.
- **ViolationPhoto** (new): one photo of an entry. Its type, size and storage key.

### Constitution Requirements

- **Tenant boundary**: every query is scoped by `CommunityId` for managers and by the home for residents. Anything outside is refused like something that doesn't exist.
- **Authorization**: two new capabilities decided by `ICommunityScopeResolver`: `ViewViolations` (Community Managers and Board Members) and `ManageViolations` (Community Managers), decided again under the community lock for a write. Residents use `ResidentAccess`.
- **API contract**: [`contracts/violations.md`](./contracts/violations.md).
- **Database/runtime**: one additive, forward-only migration.
- **File storage**: photos in R2 or MinIO under `violations/{communityId}/{violationId}/`, private.
- **Security and abuse controls**: `board-writes` limit for managers and `resident-writes` for replies; at most 100 photos per violation; content checks by bytes; `nosniff` and `no-store` on photos.
- **Observability**: each change is logged with the actor, community, violation and kind of entry, and each photo that is opened with the actor and photo id. No names, addresses or texts in logs.
- **Accessibility**: WCAG 2.1 AA with the shared patterns of spec 037, checked by axe at 390 px and 1360 px. Each photo's text says which photo it is and who added it.
- **Quality gates**: xUnit with Testcontainers for every endpoint; theories for field rules and roles; 95% coverage of changed files.
- **Frontend testing**: Karma with Angular Testing Library for services and pages, and Storybook stories per state.
- **Executable & living spec**: each scenario names its test in [`tasks.md`](./tasks.md).
- **Spec independence & parallelism**: depends on 030, 037 and 038, all merged. Fines wait for 039 (M04).
- **Autonomous delivery (no human steps)**: none. Every check runs in CI.

## Success Criteria *(mandatory)*

- **SC-001**: With no seed data, a manager records a violation, the owner answers it and the manager closes it, shown by an automated test.
- **SC-002**: No request by anyone but a resident of the home, or a Community Manager or Board Member of its community, reveals a violation or a photo.
- **SC-003**: Every status change made through the application has a history entry with its author.
- **SC-004**: Nobody gets the same email twice, whatever is retried.

## Assumptions

- **No clarifying questions were asked** (constitution §14). These are the defaults chosen.
- **Two statuses are enough.** "Owner says fixed" and "Overdue" are signs on an open violation, so a list can't show a status that no longer fits.
- **Reopening is part of "update its status"**, because otherwise a violation that was closed too early would have to be recorded again and lose its history.
- **What was recorded can't be edited.** The owner was already emailed it. A manager corrects it with a message, or closes it with a note and records it again.
- **Board Members read and don't change**, as the screen inventory says. **Company Administrators can't open violations**, because they are about residents (030 FR-003).
- **"The owner" on screen is everyone linked to the home**, as on every other resident page. Email goes to the one address on the owner record.
- **Managers can't attach a photo to a later message.** Photos come with the record and with replies.
- **Fines are left out** until M04's charge service is on `main`. The `FineAmount` of seeded violations stays stored and isn't shown.
- **Appeals and hearings are left out.** A resident disagrees by replying.
- **HEIC isn't accepted**, because most browsers can't show it. Phones convert it when a page asks for JPG.
- **Violations aren't deleted with age.**
