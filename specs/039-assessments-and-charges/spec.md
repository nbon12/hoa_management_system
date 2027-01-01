# Feature Specification: Dues and Charges

**Feature Branch**: `039-assessments-and-charges`
**Created**: 2027-01-01
**Status**: Draft
**Input**: MVP chunk M04, issue [#434](https://github.com/nbon12/hoa_management_system/issues/434): "Dues and charges: bill homes every month, post charges and credits".

## Context

A home's ledger gets charges only from seed data, so in a real community nobody ever owes anything. This feature charges each home its monthly dues on its due day, adds a late fee if the community wants one, and gives managers the screens to see who owes what and to handle the exceptions: a lost key, a credit, a check in the mail, a mistake.

## Terms

- **Ledger**: the existing append-only list of a home's charges and payments (spec 006). Entries are never changed or deleted.
- **Dues**: the home's monthly amount and due day (spec 038).
- **Month of dues**: the calendar month the dues are for. A home is charged once for each.
- **Charge date**: the date an entry has on the ledger, which is the day it was posted in the community's time zone. Dues are normally posted on the due day, so the two are the same.
- **Unpaid**: what is left of a charge after the home's payments and credits are applied in the community's order (006 FR-007b), oldest charge first.
- **Manager**: an effective Community Manager of the community.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Homes are charged their dues every month (Priority: P1)

As a resident, my monthly dues appear on my statement on my due day, and I can pay them. Nobody at the management company has to do anything.

**Why this priority**: it is what the product is for. Nothing can be collected before it.

**Independent Test**: in an active community, run the job on a home's due day, see one charge on the resident's statement, run it again, and still see one.

**Acceptance Scenarios**:

1. **Given** a home with dues of $185.00 and due day 1, **When** the job runs on January 1, **Then** its ledger has one entry "January 2027 dues" of $185.00 dated January 1, and its balance is $185.00 higher.
2. **Given** that home was charged for January, **When** the job runs again on the same day or any later day of January, **Then** nothing is added.
3. **Given** a home is due, **When** the job runs twice at the same moment, **Then** the home is charged once.
4. **Given** the dues were charged, **When** the resident opens their statement, ledger and payment page, **Then** the charge is there, the payment page offers the balance, and paying it brings the balance to $0.00.
5. **Given** it is 11:00 PM on January 1 in the community and already January 2 in UTC, or 3:00 AM UTC on January 1 and still December 31 in the community, **When** the job runs, **Then** a home due on the 1st is charged by the community's date, not by UTC's.
6. **Given** the job didn't run on the due day, **When** it runs up to the end of the next month, **Then** the missed month is charged once, dated the day it was posted.
7. **Given** a home that is retired, has dues of $0.00, or is in a community that isn't Active, **When** the job runs, **Then** it isn't charged.
8. **Given** a home that was added, brought back or given its first dues on January 10, or is in a community that was marked Active or restored on January 10, **When** its due day is the 1st, **Then** it isn't charged for January, and is charged for February.
9. **Given** a manager changes a home's dues or due day after January was charged, **When** the job runs, **Then** January isn't charged again, and February is charged at the new amount.
10. **Given** one home can't be charged because of an error, **When** the job runs, **Then** the other homes are charged, the run reports a failure so that the scheduler tries again, and the next run charges the one that was missed.
11. **Given** someone without the scheduler's secret, **When** they call the job, **Then** they get 401 and nothing is charged.
12. **Given** a resident who pays their full balance by autopay, **When** the next draft is announced or previewed, **Then** the amount includes the dues that will be charged before it.
13. **Given** a resident with unpaid dues charged on January 1, **When** they open the dashboard on January 5, **Then** the balance is shown as due January 1. **When** they owe nothing, **Then** the next due day is shown.

---

### User Story 2 - A late fee, if the community wants one (Priority: P2)

As a manager, I set a late fee for the community, and homes that miss their dues are charged it once for each missed month.

**Independent Test**: turn on a $25.00 fee after 15 days, charge two homes, pay one, run the job 15 days later, and see the fee on the other one only.

**Acceptance Scenarios**:

1. **Given** a community that never set a late fee, **When** dues stay unpaid, **Then** no late fee is ever charged, and residents aren't told there is one.
2. **Given** a fee of $25.00 after 15 days, and dues charged on January 1 that are still unpaid, in whole or in part, **When** the job runs on January 16, **Then** the home is charged one "Late fee for January 2027 dues" of $25.00. **When** it runs on January 15, **Then** it isn't.
3. **Given** that fee was charged, **When** the job runs again, twice at once, or on any later day, **Then** there is no second fee for January.
4. **Given** the dues were paid in time, or a payment that covers them is still clearing, **When** the job runs after the deadline, **Then** no fee is charged.
5. **Given** dues were charged before the fee was turned on, **When** they stay unpaid, **Then** no fee is charged for them. The same holds when the fee is raised or the days are cut: dues charged before that day get no fee.
6. **Given** a payment for the dues was returned by the bank or reversed, **When** the deadline has passed, **Then** those dues count as unpaid.
7. **Given** I open "Dues and late fees", **When** I save a fee and days, **Then** I'm told from which dues it applies and when the first one can be charged, and residents see the rule on their property page.
8. **Given** days of 0 or 61, or a fee of $0.00, over $1,000.00 or with three decimals, **When** I save, **Then** nothing is saved, and the problem is named at its field.
9. **Given** I am a Board Member, an Accountant or a resident, or manage another community, **When** I read or change the rule, **Then** I am refused with 403 `FORBIDDEN`. A Company Administrator of the community's company may do both.
10. **Given** the home was retired, **When** its old dues are still unpaid, **Then** it gets no new late fee.

---

### User Story 3 - See who owes what (Priority: P1)

As a manager, board member or accountant, I open Balances and see which homes owe money, how much and since when, and open a home to see every entry.

**Independent Test**: in a community with one home that owes, one paid up and one in credit, open Balances, see the first, switch the filter, and open its ledger.

**Acceptance Scenarios**:

1. **Given** homes that owe, are paid up and are in credit, **When** I open Balances, **Then** I see the ones that owe, highest first, each with its owner, last payment, oldest unpaid charge and balance, the total owed, and the count for each filter.
2. **Given** the list, **When** I filter, search by part of an address or owner's name in any letter case, sort by home or balance, or turn the page, **Then** exactly the matching homes are listed, 25 at a time, and the counts don't change.
3. **Given** a retired home that still owes money, **When** I open Balances, **Then** it is listed and marked "Retired". A retired home with a balance of $0.00 isn't.
4. **Given** a home, **When** I open it, **Then** I see its entries, newest first, each with its description, date, who entered it ("Automatic", "Online payment" or the person's name), the reason for a manual one, the amount and the balance after it.
5. **Given** I am a resident or a Company Administrator without a role in the community, or my role is in another community, **When** I ask for its balances or a home's ledger, **Then** I am refused with 403 `FORBIDDEN`. **When** I use my community's address with the id of another community's home, **Then** I get the same refusal.

---

### User Story 4 - Post a charge, a credit or a check, and correct a mistake (Priority: P1)

As a manager, I add what the job can't know: a charge, a credit, a check that came by mail. When an entry was wrong, I undo it with a new entry, and both stay on the record.

**Independent Test**: charge a home $75.00 for a gate key with a reason, see it on the resident's statement without the reason, record a check for it, and undo the check.

**Acceptance Scenarios**:

1. **Given** a home, **When** I add a charge of $75.00 with the description "Replacement gate key" and a reason, **Then** the balance is $75.00 higher, and the entry records my account, my name, the reason and the time.
2. **Given** that charge, **When** the resident opens their statement, **Then** they see the amount and the description, but not the reason or my name. **When** they pay their balance, **Then** it is $0.00.
3. **Given** a home, **When** I add a credit of $20.00 with a description and a reason, **Then** the balance is $20.00 lower, and below $0.00 it is shown as "in credit".
4. **Given** a check for $235.00, **When** I record it with its number and the date it was received, **Then** the balance is $235.00 lower, and the entry names the check and who recorded it.
5. **Given** a field is missing or wrong (no amount, $0.00, over $100,000.00, three decimals, no description, no reason, no check number, a date in the future), **When** I save, **Then** nothing is saved, and the problem is named at its field.
6. **Given** I press the button twice, or the answer was lost and the app sends the same entry again, **When** the second request arrives, **Then** there is one entry.
7. **Given** check 1042 for $165.00 is already on the home's ledger, **When** I record the same number and amount again, **Then** it is refused with `CHECK_RECORDED`, and nothing is added. **When** the first one was undone, **Then** it is accepted.
8. **Given** an entry that a person or the job made, **When** I undo it with a reason, **Then** a new entry of the same amount in the other direction is added that names the entry it undoes. The first one is unchanged and marked "Undone".
9. **Given** an online payment, an undo, or an entry that was already undone, **When** I try to undo it, **Then** it is refused with `CANT_UNDO`, and nothing is added. **When** two people undo the same entry at once, **Then** it is undone once.
10. **Given** a retired home, **When** I add a charge, **Then** it is refused with `HOME_RETIRED`. Credits, checks and undoing still work.
11. **Given** I am a Board Member, an Accountant, a resident or a Company Administrator, or manage another community, **When** I add or undo an entry, **Then** I am refused with 403 `FORBIDDEN`, and nothing is added. Board Members and Accountants aren't offered the buttons.
12. **Given** an archived community, **When** I add an entry, **Then** it is refused with `COMMUNITY_ARCHIVED`.

### Edge Cases

- **A due day of 29 to 31** (homes from before 038): dues are charged on the last day of a shorter month.
- **Opening balances**: a community that moves to NekoHOA adds what each home already owes as a charge, before or after it is marked Active. It never gets a late fee.
- **Dues are undone**: the month isn't charged again, and gets no late fee. A late fee it already got stays until it is undone too, and the app says so first.
- **A late fee is undone**: it isn't charged again for that month.
- **A home's dues are paid ahead**: the credit covers the dues when they are charged, so they are never late.
- **A card payment arrives while the job runs**: both are recorded, and the balance is right whichever is first.
- **The community's time zone is changed** so that a due day happens twice or is skipped: the home is still charged once for the month.
- **Autopay drafts on the due day**: dues are posted before the first draft run of the day.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The system MUST charge each current home of each Active community its monthly dues, once for each month, on or after its due day by the community's date. The database MUST make a second charge for the same home and month impossible.
- **FR-002**: A month MUST be charged only if its due day is on or after the latest of: the day the home was added, was brought back or first had dues; and the day its community was marked Active or last restored. Homes that existed when this feature was released start on that day.
- **FR-002a**: A month that wasn't charged because the home or community started after its due day MUST stay uncharged when the due day is changed later.
- **FR-003**: A missed month MUST be caught up until the end of the following month.
- **FR-004**: The job MUST be callable only with the scheduler's secret, run several times a day with the first run before the day's first autopay run, be safe to repeat, and go on when one home fails.
- **FR-005**: The late fee rule MUST be one per community: on or off, days after the charge date (1 to 60) and a flat fee ($0.01 to $1,000.00). It MUST be off until someone turns it on.
- **FR-006**: A late fee MUST be charged at most once for a home and month of dues, only for dues charged on or after the day the rule took effect, and only while part of those dues is unpaid, with payments that are still clearing counted as paid. For this, a payment counts on the day it was made, and goes first to dues it is in time for, then to older dues, and then to coming ones. A payment made before the next dues are charged therefore covers a missed month first. It never goes to anything else. So a home that missed one month and pays the later ones in time gets one fee, and one month's fee never makes another month late. Days before the community was last marked Active or restored don't count, because residents couldn't pay.
- **FR-007**: Turning the rule on, raising the fee or cutting the days MUST move the day it takes effect to the day of the change.
- **FR-008**: Balances MUST list the community's homes with the filters "Owes money" (default), "Paid up", "In credit" and "All" with counts, search by address and owner, sorting by home and balance in either direction, and pages of 25 (at most 100).
- **FR-009**: Managers MUST be able to add a charge or credit (amount, description of at most 200 characters, reason of at most 500) and record a check (amount, number of at most 20 characters, date received within the last year). Amounts are $0.01 to $100,000.00 with at most two decimals.
- **FR-010**: Every manual entry MUST record the account that made it, that person's name at the time, the reason and the moment. The record MUST outlive the account.
- **FR-011**: Ledger entries MUST NOT be changed or deleted. A mistake MUST be corrected by a new entry, linked to the one it undoes, and at most one per entry.
- **FR-012**: When payments are applied to charges, an undone entry and its undo MUST both be left out.
- **FR-013**: The reason and the name of the person MUST NOT be sent to residents.
- **FR-014**: The same manual entry sent twice MUST be recorded once.
- **FR-015**: An autopay notice or preview of the full balance MUST include dues and late fees that will be charged up to the draft date, if nothing more is paid.
- **FR-015a**: An autopay draft of the full balance MUST NOT take more than its notice announced, before the processing fee. Without a notice, because nothing was owed or the schedule was just saved, it takes no more than was owed at the last run before the draft day, or than the resident saw when they saved it. What was added to the balance later waits for the next draft. Dues charged by the day of such a draft get no late fee before the next one, unless the draft failed or was returned, or autopay was cancelled.
- **FR-016**: The resident's property page MUST show the community's late fee rule, or that there is none.

### Key Entities

- **Ledger entry (`LedgerEntry`)**: gains the month of dues it is for (dues and late fees), who entered it, their name, the reason, and the entry it undoes.
- **Dues settings (`CommunityDuesSettings`)**: one per community that set a late fee: on or off, fee, days, the day it took effect, and who changed it last.
- **Home (`Property`)**: gains the day its dues start. Its own late fee columns are no longer used.

### Constitution Requirements

- **Tenant boundary**: ledger entries belong to a home and homes to a community. Every query filters by the community, and a home of another community is refused like one that doesn't exist. The job crosses communities on purpose: it has no user, returns only counts, and writes to each home under its own community.
- **Authorization**: balances and ledgers need `ViewAssociationData` (Community Manager, Board Member, Accountant). Adding and undoing entries need a new `ManageCharges` (Community Manager). The late fee rule needs a new `ManageDues` (Community Manager, Company Administrator). All are decided by `ICommunityScopeResolver`, and for a write again under the community lock.
- **API contract**: [`contracts/dues.md`](./contracts/dues.md).
- **Database/runtime**: one additive migration. Each home is charged in its own short transaction, under the community lock and the ledger's home lock.
- **File storage**: none.
- **Security and abuse controls**: writes use the `board-writes` rate limit. The job uses the scheduler's secret and is outside the public limiter.
- **Observability**: each manual entry, undo and rule change is logged as a sensitive event with the actor, community, home and entry ids, and the kind, never the amount, description or reason. The job logs counts only.
- **Accessibility**: WCAG 2.1 AA with the shared patterns of spec 037; artboards and stories are checked by axe at 390 px and 1360 px.
- **Quality gates**: xUnit with Testcontainers for the job, every endpoint and every refusal; theories for dates and field rules; 95% coverage of changed files.
- **Frontend testing**: Karma with Angular Testing Library, Storybook stories per state, and one Playwright run from a manager's charge to the resident's statement.
- **Executable & living spec**: each scenario names its test in [`tasks.md`](./tasks.md). Specs 006 and 038 are updated where this feature changes what they say.
- **Spec independence & parallelism**: depends on 006, 030, 037 and 038, all merged. 041 (fines), 044 (homes that owe money) and 045 build on it.
- **Autonomous delivery (no human steps)**: none. Every check runs in CI. Payments stay in Stripe's test mode.

## Success Criteria *(mandatory)*

- **SC-001**: A home added in the app in an Active community is charged, appears in Balances, and is paid to $0.00, with no seed data and no engineer, shown by one automated test.
- **SC-002**: However often and however concurrently the job runs, no home has two charges for one month.
- **SC-003**: The job charges 500 homes in under 60 seconds.
- **SC-004**: Balances of a community with 2,000 homes open in under 2 seconds.
- **SC-005**: For every entry on a ledger it can be told whether the system, an online payment or which person made it.

## Assumptions

- **No clarifying questions were asked** (constitution §14). These are the defaults chosen.
- **Dues are monthly.** Quarterly or yearly dues and special assessments come later. A one-time charge covers them until then, one home at a time.
- **No part months.** A home added after its due day starts with the next month. A manager can add a charge for the rest.
- **Charging starts by itself** when a community is Active, as the M02 design says ("dues start on each home's next due day").
- **The late fee is a flat amount.** The law and the community's documents limit it; the page says so, and the app doesn't check it. Interest stays out: no finance charge is ever posted.
- **Manual charges are applied last**, after dues and fees, and never get a late fee.
- **The check's reason is fixed** to "Check received by mail", because the form asks for the number and date instead.
- **Residents aren't emailed** about a new charge. That belongs to notification settings (M09) if it is wanted.
- **Undoing is for a whole entry.** Part of one is corrected with a charge or a credit.
- **An online payment is refunded in Stripe**, which already records it on the ledger (006).
- **Accountants can look but not post**, as the M02 design says.
