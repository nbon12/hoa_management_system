# Implementation Plan: Account recovery

**Branch**: `042-account-recovery` | **Date**: 2027-01-01 | **Spec**: [spec.md](./spec.md)

## Summary

One service sets passwords, for a link and for a signed-in person, and ends everything else that is open in the same transaction. Three screens and the account menu, from spec 037's shared components. No new package, job, setting or infrastructure. One migration.

## Technical Context

- **Backend**: C# / .NET 9, FastEndpoints, ASP.NET Core Identity, EF Core 9 on PostgreSQL. In `HOAManagementCompany/Features/Auth/`.
- **Frontend**: TypeScript, Angular 21. Public pages in `neko-hoa/src/app/features/auth/`, the signed-in page in a new `features/account/`, the menu in `neko-hoa/src/app/shell/`.
- **Testing**: xUnit with Testcontainers; Karma with Angular Testing Library; Storybook; the design checks of 037; Playwright for SC-001.

## Constitution Check

- §3 tenancy: no tenant data. Pass.
- §4, §5: FastEndpoints, one error shape, contract documented. Additive migration. Pass.
- §8: secrets hashed, nothing personal in logs, limits on every route. Pass.
- §9, §11: every scenario maps to a test in `tasks.md`. Pass.
- §14: no human step. Pass.

## Decisions

| Decision | Why | Rejected |
|---|---|---|
| A table of hashed links | A link survives a restart and works on every instance, and "used" can be told from "expired" | Identity's own reset tokens: their keys live in one instance, and every failure looks the same |
| Identity's security stamp, hashed, in the access token (`sst`) and on the refresh token. Both are refused when it isn't the account's current one | It changes with the password, so every session made under the old one ends at once, also one that is being made at that moment | Only revoking refresh tokens: others stay in for 15 minutes, and a session renewed at the same moment survives |
| The stamp is read for each signed-in request | One lookup by key, and no cache to clear on every instance | A cache |
| A link request is always answered after 3 seconds, and its work is given up on after 2.5 | The time says nothing, whatever the mail service does, and no work is left for after the answer, when Cloud Run takes the processor away | Answering before the work is done; waiting a random time; the outbox, which would store the link as it is |
| The notice about a new password goes through the outbox, tried at once | It is how an owner learns of a break-in, so an outage must not lose it. It holds no secret | Sending it directly, as the link is |
| The account's row is locked while a password is set | Two uses of one link, or sign-in attempts at the same time, can't make the save fail or pass twice | Retrying on a conflict |
| Routes under `account` | The app renews an expired session for them | Under `auth`, where a person who filled in the form for 15 minutes would lose it |

## Slices

1. **Spec and design**: this folder, and the design map.
2. **API**: migration, links, change, ending sessions, limits (US1 to US4).
3. **Getting back in**: the two public pages and the sign-in links (US1).
4. **Changing it**: the account menu, the page, and the end-to-end test (US2, US3, SC-001).

Slice 2 touches guarded paths (Auth and the migration) and gets the independent review.
