# Implementation Plan: Violations

**Branch**: `041-violations-management` | **Date**: 2027-01-01 | **Spec**: [spec.md](./spec.md)

## Summary

One service for a violation's life, used by manager and resident endpoints, over the existing `Violations` table and two new ones. Three manager screens and two resident ones from spec 037's shared components. No new package, job or infrastructure. One migration.

## Technical Context

- **Backend**: C# / .NET 9, FastEndpoints, EF Core 9 on PostgreSQL. New folder `HOAManagementCompany/Features/Board/Violations/`; resident endpoints stay in `HOAManagementCompany/Features/Community/Violations/`.
- **Frontend**: TypeScript, Angular 21. New folder `neko-hoa/src/app/features/board/violations/`; resident pages stay in `neko-hoa/src/app/features/community/violations/`.
- **Storage**: R2 or MinIO through `IDocumentStorage`.
- **Testing**: xUnit with Testcontainers; Karma with Angular Testing Library; Storybook; the design checks of 037; Playwright for SC-001.

## Constitution Check

- §3 tenancy: every route goes through `ICommunityScopeResolver` or `ResidentAccess`, and every query is scoped. Pass.
- §4, §5: FastEndpoints, limit and offset, one error shape, contract documented. Additive migration. Pass.
- §8: no personal data in logs; photos private and never cached. Pass.
- §9, §11: every scenario maps to a test in `tasks.md`. Pass.
- §14: no human step. Pass.

## Decisions

| Decision | Why | Rejected |
|---|---|---|
| Each entry's `Number` is the violation's new version, with a unique index on violation and number | One step makes one entry. Two writers can't both take the same step, whatever the code does | A separate audit table or only log lines |
| The list's "last update" and "Owner says fixed" are read from the entries | They can't disagree with the history | Columns kept in step by hand |
| The API serves photos, after the access check | The app's content policy only allows images from itself, and a storage link works for anyone who has it until it expires | Pre-signed links, as architectural review uses for downloads |
| One request carries the record and its photos, and the app makes photos smaller first | Nothing is half saved, no abandoned uploads to clean up, and it fits Cloud Run's 32 MB request limit | Uploading photos one by one before saving |
| Photos are stored before the transaction, and deleted if it fails | A database lock must not wait for storage | Storing inside the lock |
| The email's state is read from the outbox by its dedup key, `violation:{entryId}:{n}` | No new column in a table that Payments owns | A `ViolationId` on `OutboxMessages` |
| Replies and manager changes take the community lock | The same lock that role changes and archiving take, so a person who lost access can't write | A row lock plus a second check |

## Slices

1. **Spec and design**: this folder, and the design map.
2. **API to record and read**: migration, capabilities, list, record, photos, read, for both sides (US1, and US2-AS1 to AS3).
3. **API to follow through**: messages, dates, closing, reopening, replies and their emails (US2, US3).
4. **Managers' screens** (US1, US3).
5. **Residents' screens**, and the end-to-end test (US2, SC-001).

Slice 2 touches a guarded path (the migration) and gets the independent review.
