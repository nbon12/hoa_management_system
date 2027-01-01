# Implementation Plan: Announcements and Events

**Branch**: `040-community-publishing` | **Date**: 2027-01-01 | **Spec**: [spec.md](./spec.md)

## Summary

One service for posts over the two existing tables, one job for scheduled emails, three editor screens from spec 037's shared components, and corrections to the resident announcements, calendar and dashboard. No new package. One migration.

## Technical Context

- **Backend**: C# / .NET 9, FastEndpoints, EF Core 9 on PostgreSQL. New folder `HOAManagementCompany/Features/Board/Posts/`.
- **Frontend**: TypeScript, Angular 21. New folder `neko-hoa/src/app/features/board/posts/`.
- **Infrastructure**: one Cloud Scheduler job.
- **Testing**: xUnit with Testcontainers; Karma with Angular Testing Library; Storybook; the design checks of 037.

## Constitution Check

- §3 tenancy: every query is scoped by community and every route goes through `ICommunityScopeResolver` or `ResidentAccess`. Pass.
- §4, §5: FastEndpoints, limit and offset, one error shape, contract documented. Additive migration. Pass.
- §8: no personal data in logs; emails are plain text. Pass.
- §9, §11: every scenario maps to a test in `tasks.md`. Pass.
- §14: no human step. Pass.

## Decisions

| Decision | Why | Rejected |
|---|---|---|
| `PublishedAt` is nullable and is the only status: null is a draft, later than now is scheduled | One column, can't contradict itself, and nothing has to run for a post to appear | A status column that a job flips |
| One `VisibleToResidents(now)` filter used by every resident query | One place to get right | A global query filter, which the editor pages would have to switch off |
| Keep the two tables and list them with a union | Both have data and resident readers | A new `Posts` table |
| Times travel as community-local text and the server converts them | The browser can't be trusted to know the zone's rules, and the server must check them anyway | UTC from the browser |
| An integer `Version`, checked under the community lock | Simple and visible in the contract | `xmin` |
| `OutboxMessage.PostId`. The general dispatcher skips rows that have it; post mail is sent by its own calls | Hundreds of post emails must not hold up a receipt, or a manager waiting on another request that drains the outbox | One shared queue order |
| After publishing, the open app asks the server to send in short turns; the job sends what is left | Cloud Run only gives CPU during a request, so work can't go on after the answer. Spec 033 does the same for conversions | Sending all inside the publish request; a background thread |
| The job runs at minutes 1 and 31 | Most chosen times are on the hour or half hour, and a job every few minutes would keep the database awake all day | Every 5 minutes |
| The number going is counted from the answers | The stored counter loses updates, and seed values had no answers behind them | Keeping `RsvpCount` in step. The column stays, unused, so a running older revision keeps working |

## Slices

1. **Spec and design**: this folder, and the design map.
2. **API**: migration, list, create, edit, remove, resident visibility (US1, US2).
3. **Screens**: the editor's three pages, and the resident announcements, calendar and dashboard (US1, US2).
4. **Email**: outbox, job, scheduler, and the email choice on the forms (US3).
5. **Who is coming**: answers, names, and emails about changes (US4).

Slices 2 and 4 touch guarded paths (migration, `Features/Payments` for the dispatcher, `infra/`) and get the independent review.
