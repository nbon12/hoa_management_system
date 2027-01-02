# Implementation Plan: Production environment, ready but switched off

**Branch**: `046-production-environment` | **Date**: 2027-01-02 | **Spec**: [spec.md](./spec.md)

## Summary

Add the root `infra/environments/prod` on the existing module, a scheduled promotion workflow around the gates of spec 010, a backup that proves itself by being restored, and the few application rules that Production needs. The logic is in shell scripts that run against stubs, so that the workflows only connect them.

## Technical Context

- **Backend**: C# / .NET 9. Startup options, Stripe options and `appsettings.Production.json`. No migration, no endpoint.
- **Frontend**: the build step that already writes `build-id.ts` also writes the Stripe publishable key.
- **Infrastructure**: OpenTofu 1.8, the providers already pinned. New: a Cloud Run job for the setup step, and a backup bucket in Production's root.
- **CI**: GitHub Actions and Bash, with `gcloud`, `gh`, `curl`, and `pg_dump` from the PostgreSQL 17 image that the repository already pins. No new third-party action.
- **Testing**: xUnit with Testcontainers, `tofu test` with mocked providers, shell tests with stubbed tools, and pytest for the workflow rules.

## Constitution Check

- §3 tenancy: no change. Pass.
- §7: Production's sign-in is limited to `main` and the `prod` Environment. No exported keys. Pass.
- §8: new settings have validators. Secrets are in the `prod` Environment and Secret Manager. Pass.
- §9, §11: every scenario maps to a test in `tasks.md`. Pass.
- §10: separate database, service and storage. Pass.
- §14: no approval and no human step. Everything is off until two variables are set. Pass.

## Decisions

| Decision | Why | Rejected |
|---|---|---|
| The gate is a job of its own, without an Environment or Production credentials | "Switched off" is then visible in the workflow's shape, and a check can enforce it on every pull request | An `if` on each step of one job, where one missed line reaches Production |
| Production's Workload Identity accepts only `main` in the `prod` Environment | A branch can add any workflow file, so the repository-only rule that Dev has would let it act as Production's owner | Relying on the Environment's settings alone, which no test can see |
| The proving environment is Staging by default, and Dev if a variable says so | Decision D2 is the maintainer's, so Claude doesn't weaken it, and a working path still exists | Building Staging now: it has no test tools, so today's end-to-end gates can't run there. Silently using Dev |
| The live commit is a Cloud Run traffic tag, set last. A commit that was rolled back gets the tag `rejected` | The state is in the service itself and can't disagree with it. A promotion that stops halfway is done again | A repository variable or a comment as the record |
| The image is copied from Docker Hub by digest into Production's registry | It is the scanned image that Dev ran, and Production's job needs no Dev credential | Building again. Reading from Dev's registry |
| The web app is deployed after the watch | Going back then concerns only the API, and Dev has the same order | Deploying both, and undoing both |
| Backup with `pg_dump` in an exported snapshot, with a fingerprint per table from the same snapshot | The comparison holds while people write, and the same script serves the daily run and CI | Comparing row counts afterwards, which differ on a busy database. Only the provider's history, which is 6 hours and lost with the project |
| Each environment changes its own edge rule through Cloudflare's rule API, by reference | A zone has one ruleset per phase, and two OpenTofu states that own it would overwrite each other | One ruleset in one state, which would put both environments' secrets in it and tie their applies together |
| The setup step of spec 030 runs as a Cloud Run job at the end of each promotion | It already does nothing once there is an administrator, so nobody has to remember it | A workflow started by hand with an email address as its input |

## Slices

1. **Spec, and the application in Production** (US3): this folder, startup rules, Stripe keys, the web app's key.
2. **Infrastructure** (US1-AS4, US3, US5): the root, the module's new inputs, the setup job, email settings, the edge rule.
3. **Backup and restore** (US4): scripts, the rehearsal in CI, the daily workflow.
4. **Promotion** (US1, US2): the workflow, its scripts, the check of all workflows, the runbook.

Slices 2 to 4 touch guarded paths, and so get the independent review of `.routines/merge-policy.md`.
