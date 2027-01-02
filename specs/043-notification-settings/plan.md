# Implementation Plan: Notification settings

**Branch**: `043-notification-settings` | **Date**: 2027-01-02 | **Spec**: [spec.md](./spec.md)

## Summary

A catalogue in code, a table of choices, and one class that answers "who wants this?" for a query of people or for one person. The senders ask it when they queue, and the outbox asks it again when it sends. One page for everyone, and one public page for the link in an email. No new package, job or infrastructure. One migration.

## Technical Context

- **Backend**: C# / .NET 9, FastEndpoints, EF Core 9 on PostgreSQL, in a new `HOAManagementCompany/Features/Notifications/`.
- **Frontend**: TypeScript, Angular 21, in `neko-hoa/src/app/features/account/` and, for the public page, `features/auth/`.
- **Testing**: xUnit with Testcontainers; Karma with Angular Testing Library; Storybook; the design checks of 037; Playwright for SC-003.

## Constitution Check

- §3 tenancy: every place is checked against the caller's live roles. Pass.
- §4, §5: FastEndpoints, one error shape, contract documented. Additive migration. Pass.
- §8: signed links, no address in logs, limits. Pass.
- §9, §11: every scenario maps to a test in `tasks.md`. Pass.
- §14: no human step. Pass.

## Decisions

| Decision | Why | Rejected |
|---|---|---|
| Store choices, not only opt-outs | A type can start off, and a changed default must not change what somebody chose | A row only for "off" |
| Payment alerts stay on the owner record | Consent, STOP and the phone hang on it, and the alert goes to the owner's address | Moving them, which would need a second copy of the consent rules |
| The type and place travel in the outbox row's payload | The outbox can ask again and build the link without knowing any sender | New outbox columns; asking only when queueing, which an outage of hours outlives |
| A dropped email's row is deleted | "Failed" would show as a failed email to managers | A new status |
| The links are added when the email is sent | One place, for every sender | Each renderer adding its own |
| An HMAC over recipient, type and place, with a key derived from the token signing key | Works on every instance, needs no table and no new secret | Data protection keys, which live in one instance; a table of links |
| `IPostMailPreferences` and `IArcNotificationPreferences` are replaced by one class | They were seams for this spec | Two adapters |

## Slices

1. **Spec and design**: this folder, and the design map.
2. **API**: catalogue, migration, settings, and every sender following them (US1 to US3). Guarded: Payments and the migration.
3. **The page**: notification settings, the account menu, and the auto-pay page's link (US1, US3).
4. **From the email**: links, headers and the public page (US4). Guarded: Payments.
