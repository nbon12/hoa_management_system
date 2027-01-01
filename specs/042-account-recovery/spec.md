# Feature Specification: Account recovery

**Feature Branch**: `042-account-recovery`
**Created**: 2027-01-01
**Status**: Draft
**Input**: MVP chunk M08, issue [#438](https://github.com/nbon12/hoa_management_system/issues/438): "Account recovery: forgotten and changed passwords".

## Context

"Forgot password" on both sign-in pages is text that does nothing, so a person who forgot their password, or was locked out after too many tries, has no way back in. Nobody can change their password either. This feature adds a reset by email, a page to change the password while signed in, and the account menu that leads to it.

## Terms

- **Reset link**: an emailed address that lets its holder choose a new password once, for 1 hour.
- **Session**: one browser that is signed in to an account.
- **Connected AI app**: an app the person allowed to read their documents (spec 034).
- **Password rules**: at least 8 characters, with an uppercase letter, a lowercase letter, a number and a symbol.
- **Sign-in lock**: an account refuses sign-in for 30 minutes after 10 wrong passwords (spec 017).

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Get back in with a link (Priority: P1)

As a person who can't sign in, I ask for a link by email and choose a new password with it.

**Why this priority**: without it, a forgotten password ends somebody's access for good.

**Independent Test**: a person whose account is locked asks for a link, opens it, chooses a new password and signs in with it. The old password doesn't work any more.

**Acceptance Scenarios**:

1. **Given** I am on the sign-in page or the company sign-in page, **When** I choose "Forgot password", **Then** I get the page "Forgot your password?", and "Back to sign in" returns me to the page I came from.
2. **Given** an account with my email, **When** I ask for a link, in any letter case, **Then** I get exactly one email with a link that works for 1 hour.
3. **Given** an email with an account and one without, **When** a link is asked for each, **Then** both get the same status, the same body and an answer after the same time, and the address without an account gets no email.
4. **Given** something that isn't an email address, **When** I ask for a link, **Then** the problem is named at the field and nothing is sent.
5. **Given** a link that works, **When** I choose a new password that follows the rules, **Then** I can sign in with the new one and not with the old one, and I get an email that my password was changed.
6. **Given** a link that was already used, or my password was changed after it was sent, **When** I open it or save with it, **Then** it is refused with `RESET_LINK_USED` and my password stays as it is.
7. **Given** a link that is more than 1 hour old, **When** I open it or save with it, **Then** it is refused with `RESET_LINK_EXPIRED` and my password stays as it is.
8. **Given** a link that was never issued, or an address without one, **When** I open it or save with it, **Then** it is refused with `RESET_LINK_INVALID`.
9. **Given** a link that doesn't work, **When** the page tells me so, **Then** it says why, and "Send me a new link" brings me to the page that sends one. **When** it stops working between opening and saving, **Then** the page also says that my password was not changed.
10. **Given** a password that breaks the rules, or two that don't match, **When** I save, **Then** the problem is named at its field and the link still works.
11. **Given** the sign-in lock is on, **When** I choose a new password with a link, **Then** I can sign in at once.
12. **Given** a link that works, **When** I open it, **Then** the page names the email address whose password changes.
13. **Given** the same link is used twice at the same moment, **Then** one of them changes the password and the other is refused with `RESET_LINK_USED`.

---

### User Story 2 - Change it while signed in (Priority: P1)

As a person who is signed in, I change my password and stay signed in here.

**Independent Test**: a person opens the account menu, chooses "Password", gives the current and a new one, and carries on without signing in again. The new password signs in, and the old one doesn't.

**Acceptance Scenarios**:

1. **Given** I am signed in, in resident mode, board mode or the company area, **When** I open the menu under my initials, **Then** I can choose "Password" or "Sign out", and "Password" opens the page in the area I am in.
2. **Given** my current password and a new one that follows the rules, **When** I save, **Then** the new one works and the old one doesn't, I stay signed in here, and I get an email that my password was changed.
3. **Given** a wrong current password, **When** I save, **Then** it is refused at that field and nothing changes.
4. **Given** a new password that breaks the rules, or two that don't match, **When** I save, **Then** the problem is named at its field and nothing changes.
5. **Given** I gave a wrong current password as often as the sign-in lock allows, **When** I try again, even with the right one, **Then** it is refused with `TOO_MANY_ATTEMPTS`, and the page offers a link by email instead.
6. **Given** I am not signed in, **When** I send the change, **Then** it is refused with 401 `UNAUTHORIZED`.

---

### User Story 3 - Everyone else is signed out (Priority: P1)

As a person whose password may be known to somebody else, I change or reset it, and nobody else is left in my account.

**Independent Test**: one account is signed in in two browsers and has a connected AI app. After a change in the first, the second and the app are refused on their next request. After a reset, both browsers are.

**Acceptance Scenarios**:

1. **Given** I am signed in in two browsers, **When** I change my password in one, **Then** the next request of the other is refused with 401, it can't renew its session, and the first carries on.
2. **Given** I am signed in in two browsers, **When** my password is reset with a link, **Then** the next request of both is refused with 401 and neither can renew its session.
3. **Given** a connected AI app, **When** I change or reset my password, **Then** the app's next request is refused and it is gone from my list of connected apps.
4. **Given** another browser renews its session or signs in with the old password at the moment I change my password, **Then** the session it gets doesn't work.
5. **Given** another person is signed in, **When** I change or reset my password, **Then** they stay signed in.

---

### User Story 4 - Nobody can abuse it (Priority: P1)

As an account holder, I am not flooded with emails, and nobody can guess their way into my account here.

**Independent Test**: one client that keeps asking is refused, and one account gets at most 5 links in an hour however many clients ask.

**Acceptance Scenarios**:

1. **Given** one client sent as many requests in a minute as the sign-in limit allows, **When** it asks for a link, opens one, saves with one or changes a password once more, **Then** it is refused with 429, and another client isn't.
2. **Given** an account got 5 links in the last hour, **When** another is asked for, **Then** the answer is the same as always and no email is sent.
3. **Given** a link, a password or an email address, **When** any of this runs, **Then** no link and no password is in the logs or stored as it is.

### Edge Cases

- **Two links were sent**: both work until one is used. Then neither does.
- **The email can't be delivered**: the answer stays the same, so that it says nothing about the account. The failure is logged without the address. An email that takes longer than 2.5 seconds to hand over is given up on, and the person asks again.
- **A tab's session ends while it signs out**: signing out still ends the session of that browser.
- **The person's sign-in email changes after a link was sent**: the link stops working, because whoever reads the old mailbox may be somebody else. It is refused with `RESET_LINK_INVALID`.
- **Somebody finds a signed-in browser**: without the password they can neither change it nor move the sign-in email to get a link.
- **The account's email isn't the owner record's email**: links only go to the address the person signs in with.
- **The person has no home or community left**: recovery works for every account.
- **Somebody is signed in in the browser where they open a link**: the link decides whose password changes, and the browser is signed out after it.
- **The new password is the same as the old one**: accepted. Everyone else is signed out all the same.
- **The person can't open the mailbox any more**: the page tells everyone who asks for a link to ask the person who manages their community, who can invite another address.
- **The page is reloaded after the link was opened**: the link is gone from the address bar, so the page says to open it from the email again.
- **The connection fails while saving**: the page says so and keeps what was typed.
- **Another tab of the same browser is open during a change**: it stays signed in.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Both sign-in pages MUST link to a public page that asks for an email address and sends a reset link.
- **FR-002**: The answer to that request MUST be the same, in status, body and time, whether or not the address has an account, whether or not an email was sent, and whether or not it could be delivered.
- **FR-003**: A reset link MUST hold at least 256 random bits, work once, and work for 1 hour. Only its hash is stored.
- **FR-004**: The secret of a link MUST be in the part of the address that browsers don't send to servers, and the page MUST remove it from the address bar when it opens.
- **FR-005**: A link that doesn't work MUST be refused with `RESET_LINK_USED`, `RESET_LINK_EXPIRED` or `RESET_LINK_INVALID`, both when it is opened and when it is saved with. A link that was used and is too old counts as used.
- **FR-006**: A new password MUST follow the password rules on the server. Each broken rule MUST be named. A refused password MUST NOT use up the link.
- **FR-007**: A person who is signed in MUST be able to change their password by giving the current one. Wrong ones MUST count towards the sign-in lock.
- **FR-008**: A reset MUST end the sign-in lock.
- **FR-009**: Changing or resetting a password MUST end every other session at its next request, disconnect every connected AI app, and void every link that is still open, in the same transaction as the new password.
- **FR-010**: After a change, the browser it was made in MUST stay signed in. After a reset, nobody is.
- **FR-011**: The account MUST be emailed when its password was changed or reset, with what to do if it wasn't them. If that email can't be sent, it MUST be tried again every hour for a day.
- **FR-012**: All four requests MUST use the per-client sign-in limit. One account MUST get at most 5 links an hour, not counting those that the mail service certainly didn't take.
- **FR-013**: The initials in the top bar MUST open an account menu with "Password" and "Sign out". It replaces the bell with a made-up number, which signed people out, and the separate "Sign out".
- **FR-014**: Every request, reset, change and refusal MUST be logged with the account's id where there is one, and never with an email address, a link or a password.
- **FR-015**: Moving the sign-in email to another address MUST take the current password, because a link sent to it can replace the password. The old address MUST be emailed when it moves, as in FR-011.

### Key Entities

- **PasswordReset** (new): one link. Its account, the hash of its secret, when it was made, when it stops working, and when it was used or voided.
- **RefreshToken** (existing): gains a mark that ties it to the password it was made under.

### Constitution Requirements

- **Tenant boundary**: none. An account isn't tenant data, and nothing here returns any.
- **Authorization**: the three reset requests are anonymous and authorized by the link alone. The change acts on the caller's own account only.
- **API contract**: [`contracts/account-recovery.md`](./contracts/account-recovery.md).
- **Database/runtime**: one additive, forward-only migration. Every signed-in browser renews its session once after the release, without signing in.
- **File storage**: none.
- **Security and abuse controls**: FR-002 to FR-012. Answers are `no-store`, and the page with the link sends no referrer.
- **Observability**: FR-014.
- **Accessibility**: WCAG 2.1 AA with the shared patterns of spec 037, checked by axe at 390 px and 1360 px. The menu works by keyboard.
- **Quality gates**: xUnit with Testcontainers for every endpoint; theories for field rules and links; 95% coverage of changed files.
- **Frontend testing**: Karma with Angular Testing Library for services and pages, and Storybook stories per state.
- **Executable & living spec**: each scenario names its test in [`tasks.md`](./tasks.md).
- **Spec independence & parallelism**: depends on 030, 034 and 037, all merged.
- **Autonomous delivery (no human steps)**: none. Every check runs in CI. Where email isn't set up, the page answers as always and the server logs that the link wasn't delivered.

## Success Criteria *(mandatory)*

- **SC-001**: A locked-out person gets from "Forgot password" to being signed in with one email, shown by an automated test.
- **SC-002**: No difference in status, body or time tells an account from no account.
- **SC-003**: After a change or reset, the next request of every other session is refused.
- **SC-004**: No link works twice or after 1 hour.

## Assumptions

- **No clarifying questions were asked** (constitution §14). These are the defaults chosen.
- **An address without an account gets no email.** Telling a stranger's inbox that somebody typed its address would be unasked mail, and mail to made-up addresses harms delivery for everyone.
- **A newer link doesn't void an older one.** Emails can arrive out of order, and the person clicks the first one they see.
- **Both a change and a reset disconnect AI apps**, because somebody who was in the account could have connected one.
- **A reset doesn't sign the person in.** They use the new password once, which shows that it works.
- **Other sessions end at once**, not when their 15-minute access token runs out. This costs one lookup by key for each signed-in request.
- **Passwords aren't checked against lists of leaked ones**, and old ones aren't remembered.
- **Changing the sign-in email is left out.** The Owner page already changes it, together with the owner record's email (spec 019).
- **M09 adds "Notification settings" to the account menu.**
