# Implementation Plan: Homes and Owners

**Branch**: `038-properties-and-owners` | **Date**: 2027-01-01 | **Spec**: [spec.md](./spec.md)

## Summary

One backend service for homes (fields, duplicate rule, list, retire), one for the import, and one endpoint that invites owners through spec 030's `InvitationService`. Three screens built from spec 037's shared components. No new package and no migration.

## Technical Context

- **Backend**: C# / .NET 9, FastEndpoints, EF Core 9 on PostgreSQL. New folder `HOAManagementCompany/Features/Board/Homes/`.
- **Frontend**: TypeScript, Angular 21. New folder `neko-hoa/src/app/features/community-settings/homes/`.
- **Testing**: xUnit with Testcontainers; Karma with Angular Testing Library; Storybook; the design checks of 037.
- **Scale**: up to 2,000 homes in a file and a few thousand in a community.

## Constitution Check

- §3 tenancy: every query is scoped by community and every route goes through `ICommunityScopeResolver`. Pass.
- §4, §5: FastEndpoints, limit and offset, one error shape, contract documented. Pass.
- §8: no personal data in logs; no file kept. Pass.
- §9, §11: every scenario maps to a test in `tasks.md`. Pass.
- §14: no human step. Pass.

## Decisions

| Decision | Why | Rejected |
|---|---|---|
| `ManageHomes`, a new capability | Same holders as `ManageResidents` today, but M04 and later specs may separate them | Reusing `ManageResidents` |
| The duplicate rule is checked under `CommunityLocks`, comparing normalized addresses in memory | No migration, no failure on existing data that already has duplicates, and the import needs all addresses anyway | A unique index on a normalized column |
| Status `retired` in the existing `Property.Status` | The column exists and means this | A new column or soft delete |
| Retired homes are excluded where homes are **counted or offered** (Residents area, directory, inviting), and residents keep access | Their history and debt must stay reachable | A global query filter, which would hide ledgers too |
| The file is sent twice, and the server keeps nothing | No stored personal data, no expiry, and the second check catches changes in between | Storing the checked file under a token |
| A small CSV reader in the service | .NET has none fit for this, and the format is small. Row numbers must match the spreadsheet | A new package |
| Batches of 50 with a cursor by home id | Ends even when some homes can't be invited, and keeps each request short | One long request; a background job |
| One resident link path: invitations | 030 already built it; claim codes need an owner contact and stop working once a home has a resident | A staff screen that issues claim codes (#271 option a) |

## Slices

1. **Spec and design**: this folder, and the design map.
2. **API for US1**: list, read, add, edit. Nothing links to it yet.
3. **Screens for US1**: the Homes section and the form, and the resident pages that assumed seed values.
4. **US2**: import, API and screen.
5. **US3**: inviting owners, the whole journey as one test, and spec 017 amended (#271).
6. **US4**: retire and bring back.

Slices 2, 5 and 6 touch guarded paths only if they change `Features/Auth` or `Features/Payments`. Slice 6 does (autopay on a retired home), so it gets the independent review.
