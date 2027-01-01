# Feature Specification: Homes and Owners

**Feature Branch**: `038-properties-and-owners`
**Created**: 2027-01-01
**Status**: Draft
**Input**: MVP chunk M03, issue [#433](https://github.com/nbon12/hoa_management_system/issues/433): "Homes and owners: add, edit and import from a file". Covers [#271](https://github.com/nbon12/hoa_management_system/issues/271).

## Context

A home can only be created by seed code. A community added in the app (spec 030) therefore never has homes, so nobody can be invited to one. This feature gives the people who run a community a **Homes** section in Community settings: list, add, edit, import, invite the owners, and retire.

## Terms

- **Home**: a property in one community (the existing `Property` record). It is **current** or **retired**.
- **Owner**: the home's owner of record (the existing `Owner` record). It is contact data, not an account. Every home added here has one.
- **Resident access**: whether an account is linked to the home (spec 030). A home **has access** when at least one person is linked, is **invited** when nobody is but an invitation is open, and otherwise has **no resident**. An expired invitation doesn't count as open, and is shown as **invitation expired**.
- **Manager**: in this spec, an effective Community Manager of the community or a Company Administrator of its company.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - See, add and edit homes (Priority: P1)

As a manager, I open Homes in a community's settings, find a home by address, owner or email, add one that is missing, and correct one that is wrong.

**Why this priority**: nothing else works until a community has homes.

**Independent Test**: in a community with no homes, add one, find it by its owner's email, change its monthly dues, and see the new amount in the list.

**Acceptance Scenarios**:

1. **Given** a community with no homes, **When** I open Homes, **Then** it says the community has no homes yet and offers "Import homes" and "Add a home".
2. **Given** I fill in an address, an owner, the monthly dues and the due day, **When** I choose "Add home", **Then** the home and its owner are saved in that community only, it gets an account number of its own, and the list shows it with "No resident".
3. **Given** 30 homes, **When** I open Homes, **Then** I see 25 of 30 in natural address order ("2 Elm St" before "10 Elm St"), each with its owner, monthly dues, due day and resident access, and the counts of current homes, homes with no resident, invited homes and retired homes.
4. **Given** several homes, **When** I search part of an address, an owner's name or an owner's email in any letter case, **Then** exactly the matching homes are listed, and the counts on the filters don't change.
5. **Given** a home, **When** I change its monthly dues, due day, address or owner and save, **Then** only what I changed is saved, and the home's residents see the new values.
6. **Given** a field is missing or wrong (no address, a state that isn't two letters, a due day of 29, a negative amount, an email without "@"), **When** I save, **Then** nothing is saved and each problem is named at its field.
7. **Given** "12 Lantern Way" is already a home in the community, **When** I add "12  lantern way." with the same ZIP code, or change another home's address to it, **Then** it is refused with `HOME_EXISTS`, the message names the home, and nothing is saved.
8. **Given** I manage community A only, **When** I list, read, add or change homes of community B, **Then** each request is refused with 403 `FORBIDDEN`, the same as for a community that doesn't exist, and nothing in B changes. **When** I use A's address with the id of one of B's homes, **Then** I get the same refusal.
9. **Given** I am a Board Member, an Accountant or a resident, **When** I make any of these requests, **Then** I am refused with 403 `FORBIDDEN`.
10. **Given** an archived community, **When** a Company Administrator opens Homes, **Then** the list is shown and nothing can be changed; a write is refused with `COMMUNITY_ARCHIVED`.
11. **Given** I added a home and its owner joined, **When** they open their property, owner, directory and dashboard pages, **Then** each page works with the values I entered, and nothing about the owner is shared with neighbors until they choose to.

---

### User Story 2 - Import homes from a file (Priority: P1)

As a manager taking on an HOA with a hundred homes, I fill in a spreadsheet, see what would be added, and add all of them at once. If anything is wrong, nothing is added and I'm told what to fix.

**Why this priority**: typing a hundred homes one by one isn't a usable way to start.

**Independent Test**: import a file of three homes into an empty community. Import a second file with one bad row, and see that the count of homes didn't change.

**Acceptance Scenarios**:

1. **Given** I open "Import homes", **When** I download the template, **Then** it is a CSV with exactly the columns the import reads, and a file with those columns and one filled-in row passes the check.
2. **Given** a file of homes with no mistakes, **When** I choose it, **Then** I see how many homes would be added and a preview, and nothing is saved. **When** I choose "Add 3 homes", **Then** all three homes and their owners are saved.
3. **Given** a file in which one row of several has a due day of 31, **When** it is checked, or sent straight to be saved, **Then** nothing is saved, and the answer names the row number a spreadsheet shows, the column, the value and the problem.
4. **Given** a file in which two rows have the same address, or a row's address is already a home, **When** it is checked, **Then** the row is named with the row or home it repeats, and nothing is saved.
5. **Given** a file whose column is missing, misspelled, or there twice, **When** it is checked, **Then** the column is named and nothing is saved.
6. **Given** a file that isn't a CSV, is empty, has only the header, is over 2 MB or has more than 2,000 homes, **When** it is sent, **Then** it is refused with the rule it breaks.
7. **Given** a file saved by Excel, with quoted commas, line breaks inside quotes, blank rows, "$1,185.00" as an amount or accented letters, **When** it is imported, **Then** the values are read as they look in the spreadsheet, and row numbers still match it.
8. **Given** the file was fine when it was checked, **When** somebody adds one of its homes before I save, **Then** the save is refused naming that row, and nothing from the file is saved.
9. **Given** I am not a manager of the community, **When** I send a file to be checked or saved, **Then** I am refused with 403 `FORBIDDEN` and nothing is saved.

---

### User Story 3 - Invite the owners (Priority: P1)

As a manager, once the homes are in, I invite their owners to the app, one by one or all at once, without typing the addresses again.

**Why this priority**: it is the step that turns a list of homes into a community that uses the product. It is also the production way to join a home (#271).

**Independent Test**: in a new community with two homes that have an owner email and one that doesn't, invite all owners, mark the community Active, sign up from one emailed link, and see that home as its resident.

**Acceptance Scenarios**:

1. **Given** a new community, added in the app and with no seed data, **When** its homes are imported, its owners are invited and it is marked Active, **Then** each owner is emailed a link, and an owner who signs up from it sees their home.
2. **Given** current homes that have an owner email, no resident and no open invitation, **When** I choose "Invite owners", **Then** I'm told how many would be invited, how many have no owner email, and whether the emails go out now or when the community is marked Active. **When** I confirm, **Then** exactly those homes get one invitation each, to their owner's email.
3. **Given** I already invited them, **When** I choose it again, **Then** nobody gets a second invitation.
4. **Given** one owner can't be invited (for example the email is my own, or that person already got the most emails allowed in a day), **When** I invite all owners, **Then** the others are still invited and I'm told which home was left out and why.
5. **Given** one home with an owner email and no resident, **When** I choose "Invite owner" on its row and confirm, **Then** that owner is invited, and the row shows "Invited".
6. **Given** an invitation to an owner has expired, **When** I open Homes, **Then** the home shows "Invitation expired" and counts as "No resident", **and when** I invite its owner again, the expired invitation is replaced.
7. **Given** an owner's invitation is open and the email was mistyped, **When** I change the owner's email, **Then** the invitation to the old address is revoked, its link is refused with `INVITATION_INVALID`, and I can invite the new address.
8. **Given** I am not a manager of the community, **When** I ask to invite its owners, **Then** I am refused with 403 `FORBIDDEN` and no invitation is made.

---

### User Story 4 - Retire a home and bring it back (Priority: P2)

As a manager, when two lots are merged or a home was added by mistake, I retire it, so it stops being charged and counted, without losing its history.

**Independent Test**: retire a home that has an open invitation and active autopay, see that both stopped and its ledger is unchanged, then bring it back.

**Acceptance Scenarios**:

1. **Given** a home, **When** I choose "Retire home", **Then** I'm told what stops (dues, and autopay and open invitations if it has them) and what stays (what it owes, its history), and it happens only after I confirm.
2. **Given** a home with active autopay and a pending invitation, **When** it is retired, **Then** autopay is cancelled, its residents are emailed that autopay ended, the invitation's link is refused with `INVITATION_INVALID`, and its ledger is unchanged.
3. **Given** a retired home, **When** I look at Homes, **Then** it is only under "Retired"; it isn't in the Residents area or the neighbor directory, and isn't counted there.
4. **Given** a retired home, **When** anyone invites a person to it, or a resident turns on autopay, **Then** it is refused with `HOME_RETIRED`.
5. **Given** a retired home, **When** I choose "Bring back", **Then** it is current again with the same account number, owner, dues and history. Autopay and invitations stay ended.
6. **Given** I am not a manager of the community, **When** I retire or bring back one of its homes, **Then** I am refused with 403 `FORBIDDEN` and it doesn't change.
7. **Given** a retired home whose residents still have access, **When** I open it, **Then** I see who they are and can remove each of them, after confirming.

### Edge Cases

- **An address that differs only in letter case, spacing or punctuation** is the same home. The same street address with another ZIP code isn't.
- **A retired home's address is added again**: refused, and the message says to bring the retired home back.
- **Two managers add the same address at once**: one succeeds and the other gets `HOME_EXISTS`.
- **The owner is a company, or has one name**: accepted and shown as typed.
- **A home with no owner email** can be added and imported. Its owner can't be invited until an email is added.
- **One person owns several homes**: they get one invitation per home.
- **The manager is an owner too**: spec 030 doesn't let anyone invite themselves, so another manager or a Company Administrator invites them.
- **The save request is sent twice**: the second is refused because every address already exists.
- **The home is retired while an autopay charge is being processed**: the charge settles normally (spec 030).

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Community settings MUST have a Homes section for managers, listing the community's homes with search, the filters "Current", "No resident", "Invited" and "Retired" with counts, sorting by address and by owner in either direction, and pages of 25 (at most 100).
- **FR-002**: A home MUST have a street address (with its unit), city, state, ZIP code, owner, monthly dues and due day. A second owner and the owner's email are optional. Limits: address 200 characters, city 100, state two letters, ZIP code 5 or 9 digits, owner 200, second owner 200, email 254, dues $0.00 to $100,000.00 with at most two decimals, due day 1 to 28.
- **FR-003**: Each new home MUST get a unique, unguessable account number, the yearly assessment that follows from its monthly dues, no late fee, and neighbor directory settings that share nothing.
- **FR-004**: No two homes of a community, retired ones included, may have the same address and ZIP code. Letter case, spacing and punctuation MUST be ignored. The check MUST hold when two requests arrive together.
- **FR-005**: An edit MUST change only the fields that were sent.
- **FR-006**: The import MUST check every row by the same rules as FR-002 and FR-004, report every problem it finds, and save all rows or none. Saving MUST check the file again.
- **FR-007**: The import MUST accept UTF-8 and Excel's Western encoding, and refuse files over 2 MB or 2,000 homes. File content MUST be treated as text.
- **FR-008**: Inviting owners MUST use spec 030's resident invitations, with all their rules: the 72-hour single-use link, waiting until the community is Active, the daily limit per recipient, and no self-invitation.
- **FR-009**: Inviting all owners MUST include each current home that has an owner email, no resident and no open invitation, exactly once; MUST go on when one can't be invited; and MUST report each one left out with the reason.
- **FR-009a**: Changing the owner's email MUST revoke an open invitation to the home that was sent to the old owner email. It MUST NOT change invitations to other people or anyone's access.
- **FR-010**: Retiring MUST, in one step, mark the home retired, cancel its autopay and revoke its open invitations. It MUST NOT change or delete its ledger, payments, owner or resident links. Its residents MUST NOT be shown a due date or dues to come. A person who also has a current home MUST be signed in to that one.
- **FR-011**: The production way to join a home MUST be the resident invitation. Claim codes (spec 017) MUST be issued only by seed and development code, and spec 017 MUST say so.

### Key Entities

- **Home (`Property`)**: belongs to one community. `Status` is `active` or `retired`.
- **Owner (`Owner`)**: one per home. The name is stored in the existing first and last name fields so that putting them together gives back what was typed.
- **Invitation**: spec 030's. Gains the revoke reasons "home retired" and "owner email changed".

### Constitution Requirements

- **Tenant boundary**: homes are scoped by `CommunityId`. Every query filters by it, and a home of another community is refused like a community that doesn't exist.
- **Authorization**: a new capability, `ManageHomes`, held by effective Community Managers of the community and Company Administrators of its company, decided by `ICommunityScopeResolver` on every request and, for a write, again under the community lock. Company Administrators don't hold association financial data (030 FR-003), so a home's balance is never sent to them.
- **API contract**: [`contracts/homes.md`](./contracts/homes.md).
- **Database/runtime**: no schema change; the columns exist. Writes that depend on what other homes exist are serialized by the existing community lock. An import is one transaction.
- **File storage**: none. The uploaded file is read in memory and not kept.
- **Security and abuse controls**: writes use the `board-writes` rate limit. Files are limited in size and rows before parsing. Adding, editing, retiring, bringing back and inviting are logged with the actor, community and home ids, and the names of changed fields, never their values. An import is one event with the number of homes. Listing logs the association-data access event.
- **Observability**: existing request traces, which carry the community and capability. No personal data in logs or traces.
- **Accessibility**: WCAG 2.1 AA with the shared patterns of spec 037; artboards and stories are checked by axe at 390 px and 1360 px.
- **Quality gates**: xUnit with Testcontainers for every endpoint; theories for field rules, file parsing and roles; 95% coverage of changed files.
- **Frontend testing**: Karma with Angular Testing Library for services and pages, and Storybook stories per state.
- **Executable & living spec**: each scenario names its test in [`tasks.md`](./tasks.md). Specs 017 and 030 are updated where this feature changes what they say.
- **Spec independence & parallelism**: depends on 030 and 037, both merged. M04 (dues) uses the amounts and due days entered here.
- **Autonomous delivery (no human steps)**: none. Every check runs in CI.

## Success Criteria *(mandatory)*

- **SC-001**: A community added in the app reaches "homes added and owners invited" with no seed data and no engineer, shown by one automated test that goes from adding the community to an owner opening their home.
- **SC-002**: A file of 2,000 homes is checked in under 5 seconds and saved in under 30.
- **SC-003**: After any refused import, the community has exactly the homes it had before.
- **SC-004**: No request by someone who isn't a manager of the community reads or changes one of its homes.

## Assumptions

- **No clarifying questions were asked** (constitution §14). These are the defaults chosen.
- **The unit is part of the street address** ("3 Harbor Court, Unit B"). A home has one address line everywhere in the product, and a separate field could only drift from it. Spec 037's drawing had two fields; this spec's artboards replace it.
- **One name field for the owner.** It fits people, couples and companies. It is stored split at the last space in the existing columns, and joined again wherever it is shown.
- **Company Administrators see a home's dues and due day**, because they set up communities before a manager exists, but not its balance.
- **Editing the owner corrects the record.** It isn't a sale: a new owner also needs the old resident removed (030) and a new invitation. Saved payment methods belong to the owner record, and a guided "home was sold" step is a follow-up issue.
- **Import only adds.** Changing many homes at once from a file is left for later.
- **Changing dues applies from the next charge.** Charging is M04's.
- **Late fees start at none**, because M04 sets one rule per community.
- **Residents of a retired home keep their access**, so they can still see its history and pay what it owes.
- **The Residents area stays** in Managers and memberships for everything about people (remove, resend, revoke). M11 may merge the two lists.
- **Inviting works in batches** of 50 homes per request, so a large community never depends on one long request.
