# Implementation Plan: Dues and Charges

**Branch**: `039-assessments-and-charges` | **Date**: 2027-01-01 | **Spec**: [spec.md](./spec.md)

## Summary

One scheduled job posts dues and late fees through the existing `LedgerService`. Staff get balances, ledgers and manual entries under `/communities/{id}/balances`, and a "Dues and late fees" section in Community settings. No new package. One migration.

## Technical Context

- **Backend**: C# / .NET 9, FastEndpoints, EF Core 9 on PostgreSQL. New folders `HOAManagementCompany/Features/Payments/Dues/` (the job and the rule) and `HOAManagementCompany/Features/Board/Balances/` (the staff side).
- **Frontend**: TypeScript, Angular 21. New folder `neko-hoa/src/app/features/board/balances/` and a settings section.
- **Infrastructure**: one Cloud Scheduler job.
- **Testing**: xUnit with Testcontainers; Karma with Angular Testing Library; Storybook; the design checks of 037; Playwright.

## Constitution Check

- §3 tenancy: staff routes are scoped by community through `ICommunityScopeResolver`. The job's cross-community query is documented in the spec. Pass.
- §4, §5: FastEndpoints, limit and offset, one error shape, contract documented. Additive migration. Pass.
- §8: no personal data or amounts in logs. Pass.
- §9, §11: every scenario maps to a test in `tasks.md`. Pass.
- §14: no human step. Pass.

## Decisions

| Decision | Why | Rejected |
|---|---|---|
| `LedgerEntry.DuesMonth`, and a unique index on home, type and month where it is set | The database makes a second charge impossible, for dues and late fees alike | A key in `DocumentNumber`; a separate billing-run table |
| Dues are dated the day they are posted, not the day they were due | Statements read balances by date, so a backdated entry would change one already read. Late days count from a date the resident could see | The due day, even when the job is late |
| `Property.DuesFrom`, set by the database to the current date for existing and new homes | One comparison covers new, restored and first-time dues, and the release never charges a past month | Deriving it from several timestamps |
| One transaction a home, under the community lock | Retiring, archiving and editing take the same lock, so the job can't charge a home that was just retired, and one bad home can't stop the rest | One transaction a community |
| The job runs at 11:11, 13:11 and 21:11 UTC | 11:11 is after midnight and the same date in every US zone, and before the 14:41 autopay run. The others are for a run that failed | Once a day; every hour, which adds nothing |
| A new settings table, not `HoaPaymentConfig` | A row there replaces every payment default of the deployment for the community | New columns on it |
| Editing the rule moves `LateFeeFrom` only when it gets stricter | Nobody is charged by a rule that wasn't there when their dues were charged, and loosening it can't let anyone off by accident | Keeping a copy of the rule on each dues entry |
| `OpenCharges`: one function that applies payments to charges, used by the statement, the late fee, the dashboard and the balances list | Four places must agree on what is unpaid | A query for each |
| The entry's id comes from the app | The primary key makes a repeated request harmless | An idempotency table |
| "Undo" adds a linked opposite entry; the M02 drawing only had "add a credit" | A returned check must make the dues unpaid again, which a separate charge can't do | Only credits and charges |
| Dialogs for the three forms, as M02 drew them | Each has two or three fields and is about the ledger behind it | Separate pages |

## Slices

1. **Spec and design**: this folder, and the design map.
2. **Dues**: migration, job, scheduler, and the resident's due dates and autopay preview (US1).
3. **Late fee**: rule, settings section, job, and the resident's property page (US2).
4. **Balances API**: list, ledger, manual entries and undo (US3, US4).
5. **Balances screens**, and the end-to-end test (US3, US4).

Slices 2 to 4 touch guarded paths and get the independent review.
