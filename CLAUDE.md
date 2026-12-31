# HOAManagementCompany Development Guidelines

Auto-generated from all feature plans. Last updated: 2026-10-29

## Active Technologies
- C# / .NET 9.0 (backend); TypeScript / Angular 17+ (frontend) (006-stripe-payments)
- PostgreSQL (Neon in production, Testcontainers in CI/local). New tables: `PaymentTransactions`, `ProcessedWebhookEvents`. Modified tables: `Owners` (+Stripe customer ID, alert opt-in flags, alert phone), `RecurringPayments` (vaulted PM reference + mandate fields; drop raw/masked card/bank fields). (006-stripe-payments)
- C# / .NET 9.0 (backend); TypeScript / Angular 17.3 (frontend) + Backend — FastEndpoints, EF Core 9 (Npgsql), **Stripe.net**, (006-stripe-payments)
- PostgreSQL — Neon in production, Testcontainers in CI/local. New tables: (006-stripe-payments)
- C# / .NET 9.0 + Stripe.net, SendGrid SDK, Twilio SDK (all already referenced by the backend); xUnit, Testcontainers.PostgreSQL, Microsoft.AspNetCore.Mvc.Testing (test project) (007-integration-ci-tests)
- PostgreSQL via Testcontainers for the webhook→persistence path (`WebhookEventInbox`); no schema changes (007-integration-ci-tests)
- C# / .NET 9.0 (backend); TypeScript / Angular 17.3 (frontend) + FastEndpoints (bundles **FluentValidation** — already used for (008-config-validation)
- N/A — no schema, migration, or persistence changes. (008-config-validation)
- C# / .NET 9.0 (backend); TypeScript / Angular 17.3 (frontend); GitHub + FastEndpoints, EF Core 9 (Npgsql), Serilog, Sentry; Angular CLI; (009-dev-auto-deploy)
- PostgreSQL — isolated **Neon Dev** database (separate from Staging/Prod); Cloudflare (009-dev-auto-deploy)
- HCL for **OpenTofu** ≥ 1.8 (Terraform-compatible); GitHub Actions YAML + Bash + Providers (versions pinned in `versions.tf`) — `hashicorp/google` & (010-dev-env-iac-opentofu)
- Remote state in a **single versioned GCS bucket**, per-environment prefix (010-dev-env-iac-opentofu)
- YAML (GitHub Actions workflow syntax); Trivy CLI (via `aquasecurity/trivy-action`); OpenTofu/HCL is the *scanned* artifact, not authored here + `aquasecurity/trivy-action`, `github/codeql-action/upload-sarif`, `docker/build-push-action`, `docker/setup-buildx-action`, `docker/login-action`, `actions/checkout` — all SHA-pinned (011-trivy-security-scanning)
- N/A (no application data, schema, or migrations) (011-trivy-security-scanning)
- C# / .NET 9.0 (backend); TypeScript / Angular 17.3 + Playwright 1.60 (frontend e2e) + FastEndpoints, `Microsoft.AspNetCore.RateLimiting` (built-in), OpenTelemetry (existing), `@playwright/test`; GitHub Actions (CI) (014-post-deploy-hardening)
- HCL for OpenTofu ≥ 1.8 (provisioning); GitHub Actions YAML + Bash (CI); + OpenTofu providers `hashicorp/google ~5.0`, `hashicorp/google-beta ~5.0`, (013-ephemeral-pr-envs)
- Per-PR Neon Postgres **branch** (copy-on-write from a pre-seeded `pr-base`); per-PR (013-ephemeral-pr-envs)
- C# / .NET 9.0 (backend); TypeScript / Angular 17.3 (frontend); HCL / OpenTofu ≥1.8 (infra); GitHub Actions YAML + Bash (CI) + FastEndpoints, EF Core 9 (Npgsql), ASP.NET Identity, Stripe.net, Serilog, OpenTelemetry, `Microsoft.AspNetCore.RateLimiting`; Angular, ngx-stripe; `hashicorp/google`, `kislerdm/neon` (016-security-hardening)
- PostgreSQL (Neon prod; Testcontainers CI/local). New tables: `PropertyClaimCodes`, `EmailVerifications`, `SettlementReviewQueue`. New indexes: `LedgerEntries (TransactionId, EntryType)` unique; `PaymentTransactions (PropertyId, IdempotencyKey)` unique. Identity lockout uses existing `AspNetUsers` columns. (016-security-hardening)
- TypeScript / Angular 17.3 (frontend); C# / .NET 9.0 (backend cookie endpoints) + Angular signals/standalone APIs, RxJS, ngx-stripe (CSP origins), Web Locks API + BroadcastChannel (cross-tab refresh); FastEndpoints, ASP.NET Identity/JWT (existing), FluentValidation (new `Auth:RefreshCookie` options) (020-security-hardening-subspec-d)
- N/A — no schema changes; refresh tokens already persisted hashed in PostgreSQL (020-security-hardening-subspec-d)
- C# / .NET 9.0 (backend, `HOAManagementCompany`); TypeScript / Angular 17.3 (frontend, `neko-hoa`) + FastEndpoints, EF Core 9 (Npgsql), ASP.NET Core Identity, JWT bearer issuance, `IDocumentStorage` (all existing, reused — see research.md R3); Angular standalone components/signals, existing `AuthService` claim decoding. No new package for either project. (025-board-overall-design)
- PostgreSQL (Neon in production, Testcontainers in CI/local). New tables: `Communities`, `CommunityMemberships`. Modified: `Properties` (`CommunityId`/`CommunityName` strings → `CommunityId` GUID FK), `Violations` (`CommunityId` string → GUID FK), `AspNetUsers` (+ `LastActiveMode`). **No audit table** — the FR-017 trail is Serilog-only (Clarifications 2026-08-23). (025-board-overall-design)
- C# / .NET 9.0 (backend `HOAManagementCompany`, tests `HOAManagementCompany.Tests`). No frontend change. + **Add** `AWSSDK.SimpleEmailV2` 3.7.509.10. It shares `AWSSDK.Core [3.7.501.1, 4.0.0)` with the existing `AWSSDK.S3` 3.7.511.8 (research R1). **Remove** `SendGrid` 9.* and `SendGrid.Extensions.DependencyInjection` 1.*. Existing: FluentValidation via `AddValidatedOptions`, Serilog, xUnit + `Xunit.SkippableFact`. (026-ses-email-provider)
- N/A. No schema, migration or persistence changes. (026-ses-email-provider)
- C# / .NET 9.0 (backend `HOAManagementCompany`, tests `HOAManagementCompany.Tests`); TypeScript / Angular 17.3 (frontend `neko-hoa`); HCL / OpenTofu ≥ 1.8 (one Cloud Scheduler job) + All existing: FastEndpoints, EF Core 9 (Npgsql), ASP.NET Core Identity/JWT, `ICommunityScopeResolver`, `IDocumentStorage` (R2/MinIO), `OutboxMessage` + `OutboxDispatcher` + `SesEmailProvider`, `Microsoft.AspNetCore.RateLimiting`, Serilog, `TimeProvider` (BCL). Angular standalone components and signals. OpenTofu `hashicorp/google` (already pinned). **No new packages.** (027-board-arc-review)
- PostgreSQL (Neon prod, Testcontainers CI/local). New tables: `CommunityArcSettings`, `ArchitecturalApplications` (one row per revision), `ArchitecturalAttachments`, `ArchitecturalVotes`, `ArchitecturalInfoRequests`. Modified: `OutboxMessages` (`OwnerId` nullable, + `RecipientUserId`). Attachments in R2/MinIO under `arc/`. (027-board-arc-review)
- C# / .NET 9.0 (backend `HOAManagementCompany`, tests `HOAManagementCompany.Tests`); TypeScript / Angular 17.3 (frontend `neko-hoa`) + All existing — FastEndpoints, EF Core 9 (Npgsql), ASP.NET Core Identity/JWT, `IDocumentStorage` (R2/MinIO), `OutboxMessage` + `OutboxDispatcher` + `SesEmailProvider`, `Microsoft.AspNetCore.RateLimiting`, Serilog, FluentValidation via `AddValidatedOptions`; Angular standalone components + signals, existing `AuthService` active-property claim. From 027 (shared, lands first): `ArchitecturalApplication` et al., `ArcApplicationFactory`, `Arc*` enums. **No new packages.** (029-resident-arc-requests)
- PostgreSQL (Neon prod; Testcontainers CI/local). No new tables — one additive forward-only migration `<ts>_AddResidentArcSubmission` that extends 027's tables: (029-resident-arc-requests)
- C# / .NET 9.0 (backend `HOAManagementCompany`, tests `HOAManagementCompany.Tests`); TypeScript / Angular 17.3 (frontend `neko-hoa`) + All existing: FastEndpoints, EF Core 9 (Npgsql), ASP.NET Core Identity/JWT, `ICommunityScopeResolver` (extended: `DecideAsync`, company capabilities), `IAlertProvider`/`SesEmailProvider` (direct invitation sends), `OutboxMessage` + `OutboxDispatcher`, `Microsoft.AspNetCore.RateLimiting`, FluentValidation `AddValidatedOptions`, Serilog, `TimeProvider`. Angular standalone components and signals. **No new packages.** (030-company-administration)
- PostgreSQL (Neon prod, Testcontainers CI/local). New tables: `ManagementCompanies`, `CompanyAdministratorGrants`, `CompanyDefaultSettings`, `Invitations`, `InvitationDeliveries`. Modified: `Communities` (company FK, `NormalizedName`, Onboarding/Active/Archived + lifecycle stamps), `RecurringPayments` (`EnrolledByUserId`, `CancellationReason`). ICU collation `natural_sort`. (030-company-administration)
- C# / .NET 9.0 (backend `HOAManagementCompany`, tests `HOAManagementCompany.Tests`); TypeScript / Angular 17.3 (frontend `neko-hoa`) + All existing (027/029 ARC stack). **No new packages.** (031-arc-review-refinements)
- PostgreSQL (Neon prod, Testcontainers CI/local). New table `ArchitecturalOwnerComments`. Modified: `ArchitecturalApplications` (+ `DecisionFinalAt`, `EligibleVoterCount`), `ArchitecturalAttachments` (+ `OwnerCommentId`), `CommunityArcSettings` (+ `LapseRuleCitation`). (031-arc-review-refinements)

- C# / .NET 9.0 (backend); TypeScript / Angular 17.3 (frontend) (005-otel-aspire-observability)

## Project Structure

```text
HOAManagementCompany/            # C# / .NET 9.0 backend (REST API, domain, EF Core persistence)
HOAManagementCompany.Tests/      # xUnit integration + performance tests (Testcontainers.PostgreSQL)
HOAManagementCompany.sln         # Solution file
neko-hoa/                        # Angular 21 frontend (single-page app, Storybook, Cypress/Playwright e2e)
specs/                           # Spec Kit feature specs (001-… through 009-…)
scripts/                         # Build/CI helper scripts
repowise/                        # Repowise index/config
wireframes/                      # UI wireframes
```

Note: there is no root `package.json`. Frontend npm commands run from `neko-hoa/`.

## Commands

Backend (run from repo root):
- `dotnet build`
- `dotnet test`                          # full xUnit suite (HOAManagementCompany.Tests)

Frontend (run from `neko-hoa/`):
- `npm ci`                               # install deps
- `npm run test:ci`                      # headless Karma unit tests (CI-safe)
- `npm run build`                        # production build
- `npm run e2e:ci`                       # Cypress e2e against a dev server

There is no `lint` npm script; do not run `npm run lint`.

## Code Style

C# / .NET 9.0 (backend); TypeScript / Angular 21 (frontend): Follow standard conventions

## Recent Changes
- 031-arc-review-refinements: ARC votes can be undone and recast until the decision is final (one-day grace period capped at the due date); two-step voting UI; final-decision column; homeowner comment threads; recusal waiver and board-size snapshot; lapse-rule citation. See `docs/patch-notes.md`. **No new packages.**
- 030-company-administration: Company Administrator role and company record; community lifecycle (Onboarding/Active/Archived); invitations (membership, residency, company admin) with link sign-up; sign-in without a home; per-request resident access check; autopay attribution. All existing packages; **no new packages.**
- 029-resident-arc-requests: Added C# / .NET 9.0 (backend `HOAManagementCompany`, tests `HOAManagementCompany.Tests`); TypeScript / Angular 17.3 (frontend `neko-hoa`) + All existing — FastEndpoints, EF Core 9 (Npgsql), ASP.NET Core Identity/JWT, `IDocumentStorage` (R2/MinIO), `OutboxMessage` + `OutboxDispatcher` + `SesEmailProvider`, `Microsoft.AspNetCore.RateLimiting`, Serilog, FluentValidation via `AddValidatedOptions`; Angular standalone components + signals, existing `AuthService` active-property claim. From 027 (shared, lands first): `ArchitecturalApplication` et al., `ArcApplicationFactory`, `Arc*` enums. **No new packages.**
- 027-board-arc-review: Added C# / .NET 9.0 (backend `HOAManagementCompany`, tests `HOAManagementCompany.Tests`); TypeScript / Angular 17.3 (frontend `neko-hoa`); HCL / OpenTofu ≥ 1.8 (one Cloud Scheduler job) + All existing: FastEndpoints, EF Core 9 (Npgsql), ASP.NET Core Identity/JWT, `ICommunityScopeResolver`, `IDocumentStorage` (R2/MinIO), `OutboxMessage` + `OutboxDispatcher` + `SesEmailProvider`, `Microsoft.AspNetCore.RateLimiting`, Serilog, `TimeProvider` (BCL). Angular standalone components and signals. OpenTofu `hashicorp/google` (already pinned). **No new packages.**
- 026-ses-email-provider: Added C# / .NET 9.0 (backend `HOAManagementCompany`, tests `HOAManagementCompany.Tests`). No frontend change. + **Add** `AWSSDK.SimpleEmailV2` 3.7.509.10. It shares `AWSSDK.Core [3.7.501.1, 4.0.0)` with the existing `AWSSDK.S3` 3.7.511.8 (research R1). **Remove** `SendGrid` 9.* and `SendGrid.Extensions.DependencyInjection` 1.*. Existing: FluentValidation via `AddValidatedOptions`, Serilog, xUnit + `Xunit.SkippableFact`.


<!-- MANUAL ADDITIONS START -->

## Never at-mention Claude in what you post to GitHub

Everything a session posts to GitHub posts as nbon12 (OWNER). `.github/workflows/claude.yml` starts a job
(and a Claude run, if the action's own trigger check also matches) when the at-sign followed by `claude` appears, in any letter case, in:
- an issue or PR comment, a PR review comment, or a submitted review's body;
- an issue's title or body, when the issue is **opened or assigned**.

PR titles and bodies aren't checked. Backticks, code blocks and quotes don't hide the mention, because
the workflow matches the raw text. So:
- **Never write it** in a comment, review or issue. Write "the Claude workflow" instead, and replace
  the mention the same way when you quote or copy text that contains it.
- **Never open or assign an issue** whose title or body contains it.

The only exception: nbon12 asked you, in this conversation, to start that workflow on a specific issue
or PR. Routines that post to GitHub restate this rule in one line and point here. Keep them in step.

## Patch notes: read them, and add to them when you merge

`docs/patch-notes.md` is the running log of what changed on `main`, newest first. Each entry covers behavior and contract changes, assumptions that no longer hold, shared pieces to reuse, and open follow-ups. Other agents rely on it to catch up.

- **Before starting work**, skim the entries newer than the last merge you know about, especially any that touch the area you're changing.
- **When a PR merges a feature or a behavior-changing fix**, add an entry at the top of `docs/patch-notes.md` **in that same PR**. Follow the existing entry's shape: date, title, spec link, PR link, then the sections that apply. Keep it to what someone working nearby needs to know. Dependency bumps and doc-only changes don't need an entry.

## Finishing the MVP

`docs/mvp/plan.md` defines the MVP, its chunks, and how sessions share the work, keep their context small and design screens. Status is on the [MVP board](https://github.com/nbon12/hoa_management_system/issues/430). The coordinator (`.routines/mvp-coordinator.md`) starts one session per `mvp` issue, so don't start one of those issues yourself unless it or nbon12 asked you to.

## Merging your own PR

Open your PR as a draft, and mark it ready only once [`.routines/merge-policy.md`](.routines/merge-policy.md)'s rules hold: green checks, settled reviews, a ready description and patch notes when required. Marking it ready is the decision to merge: `.github/workflows/auto-merge.yml` then squash-merges it once every check passes and every conversation is resolved. A PR that touches guarded paths (`.github/`, `scripts/pr-env-*`, `.routines/`, `CLAUDE.md`, `infra/`, Auth, Payments, migrations) isn't auto-merged: it needs an independent automated review, then the session merges it and sends nbon12 a push notification. Constitution changes stay owner-merged.

## Spec Kit workflow: PR watching

Spec Kit commands other than `/speckit.implement` (i.e. `/speckit.specify`,
`/speckit.clarify`, `/speckit.plan`, `/speckit.tasks`, `/speckit.analyze`,
`/speckit.checklist`, `/speckit.constitution`, `/speckit.taskstoissues`) only produce
Markdown/spec artifacts under `specs/`. These changes do not exercise application code, so:

- Do **not** subscribe to PR activity, watch CI, or schedule self check-ins for PRs that
  contain only Spec Kit / Markdown document changes.
- Do **not** treat CI runs triggered by such doc-only PRs as something to babysit or autofix.
- Still commit and push the artifacts and open/update the draft PR as usual.

PR watching / CI babysitting is appropriate for `/speckit.implement` and other changes that
touch application or infrastructure code — unless the user explicitly asks otherwise.

## Spec Kit workflow: use the Spec Kit feature branch

`/speckit.specify` creates a numbered feature branch (e.g. `010-dev-env-iac-opentofu`) and the
matching `specs/<branch>/` directory. **That Spec Kit feature branch is the branch to use** for
all of the feature's spec-kit work and its PR.

- Do **not** move the work onto, or push it to, any `claude/*` branch that the harness may create
  by default (this happens especially in cloud sessions). Prefer the Spec Kit feature branch even
  when a `claude/*` development branch is designated for the session.
- If the session starts on a `claude/*` branch, switch to (or create) the Spec Kit feature branch
  reported by `/speckit.specify` and commit/push the spec-kit artifacts and PR there.
- The Spec Kit scripts also key off the branch name; running them from the feature branch keeps
  `check-prerequisites.sh` and friends working without needing `SPECIFY_FEATURE` overrides.

## Git Branch Lifecycle

After merging a branch into `main`, that branch is **immutable and closed**. Do not:
- Commit to it
- Push to it
- Check it out to continue work

If more work is needed after a merge:
1. Switch to `main`
2. Pull the latest changes: `git pull origin main`
3. Create a new branch off of `main`: `git checkout -b <new-branch-name>`
4. Do all further work on the new branch

Merged branches exist only as historical artifacts. Treat them as read-only.

## Don't ask about work order — just pick and start

Per the constitution's Spec Independence & Parallelism principle (section 12), specs and
sub-specs are designed to be individually completable and, where split from a larger effort,
parallelizable. Because of this:

- Do **not** ask the user "which should come first," "what should I work on first," or any
  other question about ordering across independent specs or sub-specs.
- These questions are low-value and only delay the workflow — if specs are truly independent,
  order does not matter to the outcome.
- Instead, **pick one and start.** Use any reasonable tie-breaker (priority label if present,
  numeric spec order, or simple judgment) and proceed without waiting for confirmation.
- This does not apply to genuine hard dependencies that are explicitly documented (see
  constitution section 12) — those must still be sequenced correctly.

## No human gates: decide, build, report after

Per the constitution's Autonomous Delivery & Human Input section (section 14), the maintainer is
not a step in the pipeline. Human input arrives as feedback **after** work merges, not as a gate
before it. This is a side project; the maintainer wants to review as little as possible.

- Do **not** add to specs, plans, tasks, checklists, quickstarts, or PR descriptions: tasks or
  checklist items assigned to a person, manual verification or QA, "STOP and validate" or
  approval/sign-off checkpoints, or "things only a human can do" sections. Every check is an
  automated test or CI check.
- Do **not** ask clarifying questions mid-workflow, and do not leave `[NEEDS CLARIFICATION]`
  markers. Where a Spec Kit command says to ask the user or wait for a reply (the clarification
  questions in `/speckit.specify`, the "incomplete checklists, proceed anyway? (yes/no)" prompt in
  `/speckit.implement`), that text does not apply: pick the most defensible default, record it under
  **Assumptions**, and continue.
- **Unless otherwise specified:** when the maintainer themselves runs `/speckit.specify` or
  `/speckit.clarify` in the session (or says they want to be involved), follow their lead and ask
  what those commands call for. That covers those two phases only. Plan, tasks, analyze, implement,
  the PR and the merge stay hands-off whether or not they drove the earlier phases, and an
  explicit instruction from them applies only to the scope they named. A command that an agent,
  scheduled task or routine starts on its own is never maintainer-driven.
- Do **not** ask the maintainer to review a PR or leave it waiting on a review. The automated
  checks are the merge gate: when every required check passes, merge (or enable auto-merge)
  under `.routines/merge-policy.md`, without waiting for a person. This always holds, even if the
  maintainer drove specify or clarify. Report judgment calls after the fact, in the PR description
  and the `docs/patch-notes.md` entry.
- Do **not** add a required reviewer or manual approval as a control in CI/CD or ops. Build an
  automated guard (dry run, rate limit, kill switch, audit trail) instead.
- The only exceptions are things no automation can do: creating third-party accounts or rotating
  root credentials, billing, admin-only settings, amending the constitution, or an irreversible
  action on production data or real money that no guard bounds. Do everything else first, ship the
  work inert and safe by default, tell the maintainer once with the exact steps, and keep going. It
  never blocks a merge and never becomes a task in `tasks.md`.
- This governs how work is built and delivered, not what the product does. Product features where
  people act (a board vote, a moderation queue) are specified normally.

## Code review: every natural-language test MUST map to a real, faithful automated test

A **natural-language test (NLT)** in this repo is any Given/When/Then **Acceptance Scenario**
and any **Independent Test** line written in a `specs/<feature>/spec.md`. Each feature's
"Executable & living spec" clause already commits that *every acceptance scenario maps to an
automated test that runs on demand and passes before merge*. Code review MUST enforce that
commitment. These rules bind the code reviewer (both the project-standards and testing lenses)
whenever a change implements, modifies, or claims to complete a Spec Kit feature.

- **Existence — every NLT MUST have a test.** For each acceptance scenario and each Independent
  Test in the changed feature's `spec.md`, the reviewer MUST locate the specific automated test
  (backend xUnit test, or frontend Karma/Angular Testing Library/Playwright/Cypress test) that
  covers it, and cite the test by file and name. An acceptance scenario with **no** corresponding
  automated test is a review finding — the scenario MUST be named and the gap reported. Do not
  accept "covered by the suite" without pointing at the exact test.
- **Faithfulness — the test MUST test what the NLT describes.** For each mapped test, the reviewer
  MUST verify the test actually exercises the scenario's Given/When/Then: the arrange sets up the
  **Given**, the act performs the **When**, and the assertions verify the **Then**. A test that
  exists in name but does not assert the scenario's stated outcome MUST be flagged as *not covering
  its NLT*. Specifically flag: assertions that only prove the code "does not throw"; truthiness
  assertions where the scenario states a specific value, record set, status code, or error code;
  tests that assert a different condition than the scenario describes; tautological or mock-only
  tests that verify the mocks rather than the behavior; and tests that are skipped or disabled
  (`[Fact(Skip=…)]`, `[Theory(Skip=…)]`, `xit`/`it.skip`/`describe.skip`, `.only` that excludes
  siblings).
- **Negative and denial scenarios count.** A scenario stating a request is denied, refused, or
  fails closed (e.g. `403 FORBIDDEN`, redirect, `NO_ACTIVE_MEMBERSHIP`) MUST have a test asserting
  that exact denial — not merely that the happy path works. A missing negative-path test for a
  stated denial scenario is a finding.
- **Report format.** Report each violation against the specific scenario, quoting the scenario
  text from `spec.md` and naming either the missing test or the test whose assertions do not match
  the scenario. A finding without both the cited scenario and the cited test-or-gap is not a
  finding.
- **Enforced in CI.** `.github/workflows/spec-test-review.yml` runs this review when a PR is ready
  for review and again on every push. It follows `.claude/commands/review-spec-tests.md`, which you
  can also run yourself before marking a PR ready: `/review-spec-tests <PR#>`. On blocking findings,
  Claude fixes the tests and pushes to the PR branch, up to three times, so pull before you push again.
  Whatever is left after the last pass moves to a follow-up issue and the **Spec test verdict** check
  passes, so it never blocks for good. To dispute a finding, reply on the PR with its ID and evidence.

## Documentation is executable: the docs gate runs on every PR

`scripts/docs-test.sh` runs the examples and claims in our Markdown, and
`.github/workflows/docs-test.yml` gates every pull request to `main` or `develop` on the
documents it touches.
Run `scripts/docs-test.sh --changed origin/main` before you push a documentation change.
What it holds you to:

- A **backticked path rooted at a top-level directory is a claim that the path exists** —
  `neko-hoa/src/_headers`, `HOAManagementCompany/Program.cs`. Prose with a slash in it, and a
  path with an ellipsis in it, are not claims. When you write about something that was
  removed, leave the path as prose instead of backticking it.
- A **documented command has to be real**: `npm run <script>` must exist in
  `neko-hoa/package.json`, `dotnet … --project <path>` must point at a project, and
  `docker compose <command> <service>` must name a service the compose file defines.
- **Shell blocks must parse** as bash (`<placeholders>` are fine), and **`json` and `yaml`
  blocks must parse**. A block that is a fragment rather than a whole document says so with
  `docs-test=skip reason="..."` on its fence line.
- `tasks.md`, `plan.md`, `research.md`, handoffs and `docs/patch-notes.md` are
  **point-in-time**: the backticked paths in their prose are not checked, which matches
  constitution section 11. Their links and their examples still are. `spec.md`, `quickstart.md`, contracts and READMEs are held to the present.

The annotation contract — including how to make a block actually execute in CI — is in
`docs-tests/README.md`.

<!-- MANUAL ADDITIONS END -->
