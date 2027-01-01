# Feature Specification: Board home

**Feature Branch**: `044-board-overview`
**Created**: 2027-01-01
**Status**: Draft
**Input**: MVP chunk M10, issue [#440](https://github.com/nbon12/hoa_management_system/issues/440): "Board home: community overview and metrics". Covers [#176](https://github.com/nbon12/hoa_management_system/issues/176), [#177](https://github.com/nbon12/hoa_management_system/issues/177) and [#180](https://github.com/nbon12/hoa_management_system/issues/180).

## Context

Board mode opens on Community Home. Spec 025 built its frame: a table for numbers, a panel that explains them, and one list that describes each number. That list is empty, so the page says "No metrics yet" twice. Two mistakes stayed unseen because of it: the page asks for the numbers by names the API refuses, and a failed request looks the same as "nothing to show".

This feature fills the page: what needs attention, what was done in the last 30 days, how the community is doing, and what the community is.

## Terms

- **Number**: one figure on Community Home, with a label, a definition and sometimes a detail. Every one is listed in [`contracts/board-home.md`](./contracts/board-home.md), with exactly what it counts.
- **Current home**: a home that isn't retired.
- **Today**: the current day in the community's time zone. **The last 30 days**: today and the 29 days before it.
- **Not available**: what a number says when it can't be worked out, with the reason.
- **Board-side member**: an effective Community Manager, Board Member or Accountant of the community.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - See what needs attention (Priority: P1)

As a board-side member, I open Community Home and see at once what is waiting, and go straight to it.

**Why this priority**: it is the page people land on, and the reason to open it on an ordinary day.

**Independent Test**: seed a community with known overdue violations, open applications and balances. Community Home shows exactly those counts, and each links to its page.

**Acceptance Scenarios**:

1. **Given** violations, architectural applications and balances in my community and in another one, **When** I open Community Home as a Community Manager or Board Member, **Then** "Needs attention" shows how many violations are overdue, how many the owner says are fixed, how many applications aren't closed with the earliest due date, and how many homes owe money with the total. Each is exactly what my community's records add up to, and the same as the page it links to shows.
2. **Given** I am an Accountant, **When** I open Community Home, **Then** I see the homes that owe money, and nothing about violations or applications, neither on the page nor in the API's answer.
3. **Given** nothing is waiting, **When** I open Community Home, **Then** it says "Nothing is waiting." and each number is 0, which is not the same as "Not available". **Given** one of them isn't available, **Then** it doesn't say that.
4. **Given** I have no board-side membership in a community, **When** I ask for its numbers or its overview, **Then** I am refused with 403 `FORBIDDEN`, the same answer as for a community that doesn't exist.
5. **Given** I am a member of several communities, **When** I reload Community Home or open its address from a bookmark, **Then** I see the community I was in, not another one.

---

### User Story 2 - Know how the community is doing (Priority: P1)

As a board-side member, I read how much of the dues came in, who is late and what was done lately, and I can look up what each number means.

**Independent Test**: seed homes, charges, payments, residents and autopay with known values. Each number equals the value worked out by hand, and its definition opens from its row.

**Acceptance Scenarios**:

1. **Given** dues charged this month and last month, some paid in full, in part or not at all, **When** I open Community Home, **Then** "Dues collected this month" and "Dues collected last month" show the share of those dues that is paid, with the month and both amounts. Payments count toward charges the way statements apply them.
2. **Given** homes with charges that have been unpaid for 30, 31, 60 and 61 days, **Then** "Homes more than 30 days late" counts the last three and "Homes more than 60 days late" only the last one, each as a share of the current homes with how many homes and how much money.
3. **Given** homes with and without autopay and with and without a resident account, **Then** "Homes on autopay" and "Homes with a resident account" show the share of current homes and how many they are. "Open violations" shows how many are open.
4. **Given** payments, late fees, violations, decisions on applications and announcements inside and outside the last 30 days, **Then** "Done in the last 30 days" counts only the ones inside. Payments that were returned, refunded in full or undone, late fees that were undone, and announcements that were removed or are still scheduled don't count.
5. **Given** a number that makes no sense yet, such as dues collected when none were charged, **Then** it says "Not available" and why, and every other number still shows.
6. **Given** one number fails to be worked out, **When** I open Community Home, **Then** that one says "Not available" and "Something went wrong. Try again later.", every other number still shows, and the failure is logged with the number's id.
7. **Given** the numbers can't be loaded at all, **Then** that section says so and has "Try again", and the rest of the page still works. It never says that there are no numbers.
8. **Given** any number, **When** I choose its "What does … mean?" button, **Then** a panel with the definitions opens at that number and takes the focus, and closing it returns the focus to the button.
9. **Given** a retired home with an unpaid charge, autopay or a resident, **Then** no share of current homes counts it. Its balance still counts under "Homes that owe money", as on the Balances page.
10. **Given** I am an Accountant, **Then** I see the numbers about money, homes and announcements, and none about violations or applications.

---

### User Story 3 - Know what the community is (Priority: P2)

As a board-side member, I read the community's own record without asking the manager for it.

**Independent Test**: a manager fills in the profile. A Board Member, who can't open Community settings, reads the same values on Community Home.

**Acceptance Scenarios**:

1. **Given** a community with a complete profile, **When** I open Community Home, **Then** I see its name, how many current homes it has, its description, legal name, county, formation date, management start date and ID.
2. **Given** some profile fields are empty, **Then** each says "Not added yet", and the description is left out. **Given** I am its Community Manager, **Then** I get a link to edit the profile. **Given** I'm not, **Then** I don't.
3. **Given** a community without any home, **Then** the page says that there are no homes yet instead of showing numbers, and a Community Manager gets a link to add them.
4. **Given** a community that is still being set up, **Then** the page says "Onboarding" next to its name.

---

### User Story 4 - Choose between my communities (Priority: P2)

As a person who serves in several communities, I see them in one list and choose which one to work in.

**Independent Test**: a person with two communities opens My Communities, chooses the second one, and lands on its Community Home with its numbers.

**Acceptance Scenarios**:

1. **Given** I serve in two or more communities, **When** I open My Communities from the menu, **Then** I see exactly those, each with my role in words and its status. **When** I choose one, **Then** I land on its Community Home.
2. **Given** I hold two roles in one community, **Then** it is listed once, with both roles.
3. **Given** more than 25 communities, **Then** I can page through all of them.
4. **Given** the list can't be loaded, **Then** the page says so and has "Try again". It never says that I have no communities.
5. **Given** I serve in one community only, **Then** the menu has no My Communities entry.

### Edge Cases

- **A percentage that rounds to 0 or 100 but isn't**: shown as "Under 1%" or "Over 99%".
- **A charge that became exactly 30 days old today**: not more than 30 days late until tomorrow.
- **A home that owes money but has only newer charges**: in "Homes that owe money", not in "late".
- **A payment that is still clearing**: not collected yet, and not counted as received.
- **A community in another time zone**: today, this month and the last 30 days follow its clock, not the server's.
- **A role that ends while the page is open**: the next request is refused, and the page says that there is no access.
- **Two roles in one community**: the numbers of both show.
- **An archived community**: refused with `COMMUNITY_ARCHIVED`, as everywhere else in board mode.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Community Home MUST show, in this order: the community's name, the applications that need the caller's vote (027, Board Members only), "Needs attention", "Community numbers", "Done in the last 30 days" and "About this community".
- **FR-002**: Every number MUST come from a query over the community's own records at the time of the request. None may be typed in, estimated or remembered from an earlier request.
- **FR-003**: Every number MUST be described once, in one list on the server: id, section, label, definition, how it is worked out, who may see it, and where it leads. Adding one MUST NOT need a change in the app (025 FR-029 to FR-031).
- **FR-004**: A number that appears on another page MUST be counted by the same rule as there: violations as in Violations, balances as in Balances, applications as in Architectural Applications.
- **FR-005**: What is still unpaid MUST be decided by `OpenCharges`, as for statements and late fees.
- **FR-006**: A number that can't be worked out MUST say "Not available" and why, without affecting any other.
- **FR-007**: The caller MUST only get numbers their role may see. The others are left out of the answer.
- **FR-008**: Any board-side member MUST be able to read the community's overview. It MUST NOT contain anything about a person or a single home.
- **FR-009**: Community Home MUST keep the community in its address, as the other board pages do.
- **FR-010**: The separate address `/app/board/metrics` MUST lead to Community Home, which now has everything it showed.
- **FR-011**: My Communities MUST list every community the caller serves in, 25 a page, with roles in words.

### Key Entities

None is added. The numbers read `Properties`, `LedgerEntries`, `PaymentTransactions`, `RecurringPayments`, `UserProperties`, `Violations`, `ArchitecturalApplications` and `Announcements`. The overview reads `Communities`.

### Constitution Requirements

- **Tenant boundary**: every query is scoped by `CommunityId`. No number reads across communities.
- **Authorization**: `ViewAssociationData` for both endpoints, then each number's own capability (`ViewViolations`, `ViewArchitecturalApplications`), all decided by `ICommunityScopeResolver`.
- **API contract**: [`contracts/board-home.md`](./contracts/board-home.md). `GET /board/metrics` keeps its shape and gains `link`. `GET /communities/{communityId}/overview` is new.
- **Database/runtime**: no migration. Ledgers are only read for homes that owe money.
- **Security and abuse controls**: read only, `no-store`, and counts only: no names or addresses.
- **Observability**: each read is logged with the actor and community (025 FR-017), and each number that fails with its id.
- **Accessibility**: WCAG 2.1 AA with the shared patterns of spec 037, checked by axe at 390 px and 1360 px.
- **Quality gates**: xUnit with Testcontainers. Every number has a test that seeds known records and asserts the exact result. 95% coverage of changed files.
- **Frontend testing**: Karma with Angular Testing Library, Storybook stories per state with the design checks, and one Playwright journey.
- **Executable & living spec**: each scenario names its test in [`tasks.md`](./tasks.md). Spec 025's text about empty numbers and `/app/board/metrics` is brought up to date.
- **Spec independence & parallelism**: depends on 025, 037, 039 and 041, all merged.
- **Autonomous delivery (no human steps)**: none. Every check runs in CI.

## Success Criteria *(mandatory)*

- **SC-001**: Every number on the page has an automated test that seeds known records and asserts the exact value.
- **SC-002**: With any one number failing, every other number on the page still shows.
- **SC-003**: No request by anyone but a board-side member reveals a number or the overview of a community.
- **SC-004**: A Board Member gets from signing in to the list behind any waiting item in one click from Community Home.

## Assumptions

- **No clarifying questions were asked** (constitution §14). These are the defaults chosen.
- **The screenshots in #176 and #177 can't be opened from a session**, so the board screens in `wireframes/` are the reference, as the chunk says.
- **Only numbers the app has records for are shown.** The wireframe's collections, conveyances, delinquency notices, resident contacts, mailed statements, vendor payments and billing document have none, so they are left out rather than shown as 0.
- **Off-site owners are left out.** Homes start as "mail goes to the home" until an owner says otherwise, so the number would look certain and be wrong.
- **No column compares with last month**, except for dues. Nothing records how many homes had an account or autopay on an earlier day.
- **No number is judged** as good or bad. The app has no targets to judge by. The API keeps the "Watch" status of spec 025 for later.
- **Community photos, sub-associations and amenities are left out**: the app has no photos or amenities, and no way to add a sub-association. The calendar has its own page.
- **Company Administrators don't see Community Home.** 030 FR-003 gives them no association data.
