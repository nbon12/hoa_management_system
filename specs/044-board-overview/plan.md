# Implementation Plan: Board home

**Branch**: `044-board-overview` | **Date**: 2027-01-01 | **Spec**: [spec.md](./spec.md)

## Summary

Fill spec 025's list of numbers, add one read-only endpoint for the community's own record, and build Community Home and My Communities from spec 037's shared components. No package, migration, job or infrastructure.

## Technical Context

- **Backend**: C# / .NET 9, FastEndpoints, EF Core 9 on PostgreSQL. New folder `HOAManagementCompany/Features/Board/Home/`.
- **Frontend**: TypeScript, Angular 21, in `neko-hoa/src/app/features/board/`.
- **Testing**: xUnit with Testcontainers; Karma with Angular Testing Library; Storybook with the design checks of 037; Playwright.

## Constitution Check

- §3 tenancy: both endpoints go through `ICommunityScopeResolver`, and every query is scoped by community. Pass.
- §4, §5: FastEndpoints, limit and offset, one error shape, contract documented. Nothing is taken out of an answer. Pass.
- §8: counts only, no personal data in answers or logs. Pass.
- §9, §11: every scenario maps to a test in `tasks.md`. Pass.
- §14: no human step. Pass.

## Decisions

| Decision | Why | Rejected |
|---|---|---|
| Keep 025's `MetricDescriptor` list and endpoint | It already gives one definition per number, roles and separate failure | A new "home" endpoint that answers everything at once, where one failure takes all |
| Descriptors are plain static records, and a request-scoped `CommunityFigures` holds the queries | The list stays readable as a list. Two numbers that need the same ledgers read them once | One class per number |
| Ledgers are loaded only for homes with a balance above zero | A home that owes nothing has no unpaid charge, and most homes owe nothing | Loading every ledger on each visit, or storing totals that can drift |
| The unpaid charges of a community come from one method in `BalancesService` | "Oldest unpaid" on Balances and "late" here can't disagree | A second copy of the query |
| The link of a number is in its descriptor | A new number needs no change in the app (FR-003) | A list of addresses in the app, keyed by id |
| The overview is its own endpoint, not `GET …/profile` | The profile needs `ViewCommunitySettings`, which Board Members and Accountants don't have | Widening that capability |
| Community Home uses `libraryContext`, like the newer board pages | It keeps the community in the address, so a reload opens the same one | Remembering it in the browser |

## Slices

1. **Spec and design**: this folder, and the design map.
2. **API**: the numbers and the overview (US1 to US3).
3. **Community Home** (US1 to US3).
4. **My Communities** (US4), and the end-to-end journey.

No slice touches a guarded path.
