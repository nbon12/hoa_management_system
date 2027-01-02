# Feature Specification: Notification settings

**Feature Branch**: `043-notification-settings`
**Created**: 2027-01-02
**Status**: Draft
**Input**: MVP chunk M09, issue [#439](https://github.com/nbon12/hoa_management_system/issues/439), which covers [#211](https://github.com/nbon12/hoa_management_system/issues/211): "Notification settings for everyone".

## Context

The app emails residents, board members, managers and Company Administrators, and only failed payments can be turned on or off, on the auto-pay page. This feature adds one page where each person chooses which emails they get, and makes every sender follow it. Each of those emails gets a link to turn that kind off.

## Terms

- **Type**: one kind of email a person can recognise, such as "Announcements".
- **Optional type**: one that a person can turn off. Every other type is **always on**.
- **Place**: what a choice applies to: a community, a home or the management company.
- **Audience**: who gets a type: residents, board members, Community Managers or Company Administrators.

## The catalogue

The types are data in one list on the server. The page shows what the list says.

| Type | Audience | Place | Starts | Email |
|---|---|---|---|---|
| `announcements` | Residents | Community | On | A new announcement (040) |
| `events` | Residents | Community | On | A new event (040) |
| `request_received` | Residents | Community | On | "We received your architectural request" (029) |
| `payment_failed` | Residents | Home | Off | Auto-pay failed, or the bank returned a payment (006) |
| `review_due_soon` | Board members | Community | On | A decision is due soon (027 FR-028a) |
| `review_ended` | Board members | Community | On | The review period ended without a decision (027 FR-028) |
| `violation_replies` | Community Managers | Community | On | An owner replied about a violation (041 FR-010) |
| `community_added` | Company Administrators | Company | On | A community was added and waits to be marked Active (030) |

Always on, each with its reason on the page:

| For | Emails | Why |
|---|---|---|
| Residents | Receipts, and the amount before auto-pay takes it | They are the record of the payment |
| Residents | Violations at the home | They ask the owner to act |
| Residents | Decisions on architectural requests | They are the board's official answer |
| Residents | A changed or cancelled event the person is going to | They said they would be there |
| Residents | Leaving a home, auto-pay that ends, a community that leaves | The access or payments change |
| Company Administrators | An administrator added in recovery mode | It can be a break-in |
| Everyone | Sign-in, passwords and invitations | They keep the account safe |

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Choose which emails I get (Priority: P1)

As a person who is signed in, I see the emails I can get and turn off the ones I don't want.

**Why this priority**: without it, the only way to stop an email is to mark it as spam, which harms delivery for everyone.

**Independent Test**: a resident turns announcements off. The next announcement that is emailed adds no row to the outbox for them, and one for their neighbour.

**Acceptance Scenarios**:

1. **Given** I am a resident of one community and on the board of another, **When** I open the page, **Then** I see a group for each with only the types of my role there, and what is always on for me.
2. **Given** I never chose anything, **When** I open the page, **Then** each type shows how it starts in the catalogue.
3. **Given** an optional type is on, **When** I turn it off, **Then** it is saved at once, the page says so, and it is still off after a reload.
4. **Given** I turned a type off, **When** that email would be sent, **Then** the outbox gets no email of that type for me, and does for the others who get it.
5. **Given** I turned a type off and on again, **When** that email would be sent, **Then** the outbox gets one for me.
6. **Given** I am on two boards, **When** I turn a type off for one, **Then** I still get it for the other.
7. **Given** an email of an optional type waits in the outbox, **When** I turn the type off before it goes out, **Then** it isn't sent.
8. **Given** the save fails, **When** I change a switch, **Then** it goes back, and the page says what is still on or off.
9. **Given** I am signed in, in resident mode, board mode or the company area, **When** I open the menu under my initials, **Then** "Notification settings" opens the page in the area I am in.
10. **Given** nothing is optional for me, **When** I open the page, **Then** it says so and shows what is always on.

---

### User Story 2 - Only mine, and only what may be turned off (Priority: P1)

As an account holder, nobody else can read or change my choices, and no one misses an email that they must get.

**Independent Test**: requests for an always-on type, and for a place the caller has no role in, are refused and change nothing.

**Acceptance Scenarios**:

1. **Given** an always-on type, **When** I send a change for it, **Then** it is refused with 409 `NOTIFICATION_ALWAYS_ON`, and the email still goes out.
2. **Given** a community or home I have no matching role in, **When** I send a change for it, **Then** it is refused with 403 `FORBIDDEN` and nothing is stored.
3. **Given** my membership ended or I left the home, **When** I open the page, **Then** its group is gone, and a change for it is refused with 403 `FORBIDDEN`.
4. **Given** I am not signed in, **When** I read or change the settings, **Then** it is refused with 401.
5. **Given** two people in the same community, **When** one turns a type off, **Then** the other's settings don't change.
6. **Given** a type that doesn't exist, **When** I send a change for it, **Then** it is refused with 404 `NOTIFICATION_UNKNOWN`.
7. **Given** I change a choice, **Then** the log has my account's id, the type, the place, the old and new value and the time in UTC, and no email address.

---

### User Story 3 - My payment alerts stay as they are (Priority: P1)

As a resident who chose payment alerts, I keep that choice and find it with the others.

**Independent Test**: owners who had email alerts on, off, and texts on, see exactly that on the page after the release, and a failed payment alerts them as before.

**Acceptance Scenarios**:

1. **Given** I had payment alerts by email or by text on or off before this release, **When** I open the page, **Then** each shows what I had chosen.
2. **Given** I turn failed-payment emails on or off here, **When** a payment fails, **Then** the outbox has an email alert only if they are on, and the change is in the consent record as before.
3. **Given** I have two homes, **When** I change payment alerts for one, **Then** the other keeps its own.
4. **Given** texts are off, **When** I give a mobile number and turn them on, **Then** they are on and the consent is recorded. **When** the number is missing or wrong, **Then** the problem is named at the field and texts stay off.
5. **Given** I am on the auto-pay page, **When** I want alerts, **Then** a link takes me to them in the notification settings.

---

### User Story 4 - Turn it off from the email (Priority: P2)

As a person who got an email, I turn that kind off without signing in.

**Independent Test**: the link of an announcement email opens a page that names the type and the community. One button turns it off, and the next announcement isn't emailed to that person.

**Acceptance Scenarios**:

1. **Given** an email of an optional type, **When** I read it, **Then** it has a link that turns this type off and a link to my settings.
2. **Given** an email of an always-on type about my home or community, **When** I read it, **Then** it has a link to my settings and none to turn it off.
3. **Given** I open the link that turns a type off, signed in or not, **When** the page opens, **Then** it names the type and the place, and nothing changes until I choose "Turn off these emails".
4. **Given** I choose "Turn off these emails", **Then** the type is off for that place only, and the page says so and links to my settings.
5. **Given** a link that was changed or never issued, **When** it is opened or used, **Then** it is refused with 404 `UNSUBSCRIBE_LINK_INVALID` and nothing changes.
6. **Given** a mail app with its own "Unsubscribe" button, **When** I press it, **Then** the type is turned off with one request and no page (RFC 8058).

### Edge Cases

- **Two tabs change the same switch**: the last one wins.
- **A STOP reply turns texts off while the page is open**: saving another choice doesn't turn them on again (006 US3-AS9).
- **Somebody else in the home changes its payment alerts**: they belong to the home, so everyone there sees the change. The page says so.
- **A person leaves a community and comes back**: their choices for it are as they left them.
- **Mail about a post waits for hours and the person turns the type off**: FR-007 checks again when it is sent.
- **A community is archived**: its groups disappear.
- **A home is retired**: no announcements or events for it, and its payment alerts stay, because it can still owe money.
- **Somebody forwards an email**: the receiver can turn that type off for the sender, and nothing else. The sender can turn it on again.
- **The home gets another owner**: links in emails to the one before stop working for its payment alerts.
- **The signing key is replaced**: links in older emails stop working, and the page points to the settings.
- **The page can't be loaded**: it says so and has "Try again".

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Every kind of email in the outbox MUST belong to the catalogue, as an optional type or as always on.
- **FR-002**: The page MUST show only the types of the person's current roles, grouped by place, and the always-on emails of those roles with the reason.
- **FR-003**: A choice MUST belong to one person, one type and one place, and MUST be saved as soon as it is made.
- **FR-004**: A person without a choice MUST get what the catalogue says the type starts with.
- **FR-005**: Payment alerts MUST stay where they are stored today, on the owner record of the home, with their consent record. The page reads and changes them there. They belong to the home, not to one person.
- **FR-006**: Every sender of an optional type MUST ask for the person's choice when it queues the email.
- **FR-007**: The outbox MUST ask again when it sends an email of an optional type, and MUST drop it if the type is off by then.
- **FR-008**: A change MUST be refused for an always-on type, an unknown type, and a place where the person doesn't have the audience's role now.
- **FR-009**: Every change MUST be logged with the account's id where there is one, the type, the place, the old and new value and the time in UTC.
- **FR-010**: Every email from the outbox MUST link to the settings, and one of an optional type MUST also link to turning that type off. Notices about an account's password or sign-in address have neither.
- **FR-011**: The link that turns a type off MUST be signed, MUST name one recipient, type and place, and MUST allow nothing but reading those names and turning that type off. Opening it MUST NOT change anything.
- **FR-012**: Emails of optional types MUST carry the `List-Unsubscribe` and `List-Unsubscribe-Post` headers where the API's public address is configured.
- **FR-013**: The auto-pay page MUST link to the payment alerts instead of showing its own copy of them.

### Key Entities

- **NotificationChoice** (new): a person, a type, a place, on or off, and when it was last changed.
- **Owner** (existing): keeps the payment alert switches and the phone number.

### Constitution Requirements

- **Tenant boundary**: a place is checked against the caller's own homes, memberships and grants on every request.
- **Authorization**: the settings act on the caller's own account. The link in an email is authorized by its signature alone.
- **API contract**: [`contracts/notification-settings.md`](./contracts/notification-settings.md).
- **Database/runtime**: one additive, forward-only migration. No existing choice is moved or changed.
- **File storage**: none.
- **Security and abuse controls**: rate limits on every change; FR-011.
- **Observability**: FR-009.
- **Accessibility**: WCAG 2.1 AA with the shared patterns of spec 037, checked by axe at 390 px and 1360 px. The switches are checkboxes with visible labels, and a save is announced.
- **Quality gates**: xUnit with Testcontainers for every endpoint and sender; 95% coverage of changed files.
- **Frontend testing**: Karma with Angular Testing Library, and Storybook stories per state.
- **Executable & living spec**: each scenario names its test in [`tasks.md`](./tasks.md).
- **Spec independence & parallelism**: depends on 027, 029, 030, 037, 040, 041 and 042, all merged.
- **Autonomous delivery (no human steps)**: none.

## Success Criteria *(mandatory)*

- **SC-001**: For every optional type, an automated test turns it off and finds no email of it in the outbox.
- **SC-002**: Every owner's payment alert switches, phone number and consent history are the same before and after the release.
- **SC-003**: From an email, a person turns a type off with at most two clicks and without signing in.
- **SC-004**: A new type appears on the page after adding one entry to the catalogue.

## Assumptions

- **No clarifying questions were asked** (constitution §14). These are the defaults chosen.
- **Payment alerts aren't migrated** into the new table. They have consent records, a phone number and the STOP reply tied to the owner record, and they go to the owner's address, which needn't belong to an account.
- **#211 also lists emails that nobody sends yet**: a new architectural application, an answer to a board's question, a question to the owner, and a decision that waits for its outcome. A switch for an email that never comes would mislead, so they aren't in the catalogue until something sends them. [#502](https://github.com/nbon12/hoa_management_system/issues/502) covers sending them.
- **"We received your request" can be turned off**, because the request is also in the app. The board's decision can't.
- **Replies about violations can be turned off** by each manager. The reply is still in the app, and "Owner says fixed" is counted there.
- **The link opens a page with a button** instead of turning the type off at once, because mail scanners open links. The mail app's own button does it in one step.
- **The link doesn't expire**, because people unsubscribe from old emails too.
- **Invitations and sign-in codes don't link to the settings**: they are sent directly, often to somebody without an account.
- **Left out**: an inbox in the app, digests, push notifications, and defaults set by managers or the company. Spec 030's reserved "Notifications" sections stay hidden.
