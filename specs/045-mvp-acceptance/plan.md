# Implementation Plan: MVP acceptance

**Branch**: `045-mvp-acceptance` | **Date**: 2027-01-02 | **Spec**: [spec.md](./spec.md)

## Summary

One Playwright suite, a step in the Dev deployment that runs it, and a fix to the cleanup of test users. No screen, migration, package or infrastructure.

## Constitution Check

- §3 tenancy: the suite checks it between two homes. Pass.
- §9: Playwright for a browser journey, xUnit for the endpoint. Pass.
- §11: every scenario names its test. Pass.
- §14: no human step. Pass.

## Decisions

| Decision | Why | Rejected |
|---|---|---|
| Nine tests in series, one per scenario | A failure names the scenario, and the report is the evidence | One long test; or independent tests, which would each need the whole set-up again |
| Runs in `e2e:playwright-dev` on pull requests with no change there | It isn't tagged `@local-only` | A job of its own |
| A step of its own on Dev, `npm run e2e:mvp` | The smoke subset is read-only by contract (014) | Tagging it `@smoke` |
| Blocks promotion on Dev | It is the definition of a working version | Running it after promotion and only reporting |
| The dues job is called with its secret | Cloud Scheduler does the same | Waiting for the schedule |
| On the 29th to the 31st the manager adds the charge | It is what a manager would do | A test-only endpoint that moves dates back |
| The cleanup skips people whom a kept record names | A violation's history is never changed (041 FR-003) | Deleting histories; or making the author nullable, a migration for tests only |
| No failure files from Dev | Traces record the request headers, which include Dev's scheduler secret | Uploading them, as a pull request's environment does with its own throwaway secret |

## Slices

1. The spec, the journey, the cleanup, the Dev step and the payment fix. It touches `.github/` and Payments, so it gets the independent review.
2. Whatever the first run on Dev shows.
