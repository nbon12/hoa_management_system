# Contract: GitHub Actions workflows

Three new workflows, plus the manual `pr-env-repair.yml` added for issue #234. All gate on GitHub-native trust; none use `pull_request_target`.

## `pr-env.yml` — provision + validate

| Aspect | Value |
|--------|-------|
| Trigger | `pull_request` types `[opened, synchronize, reopened, ready_for_review]` |
| Paths | `HOAManagementCompany/**`, `neko-hoa/**`, `infra/modules/pr-environment/**`, `infra/environments/pr/**`, `.github/workflows/pr-env.yml`, `.github/actions/pr-env-tofu-init/**` |
| Guard | `github.event.pull_request.head.repo.full_name == github.repository && github.event.pull_request.draft == false` |
| Concurrency | `group: pr-env-${{ github.event.number }}`, `cancel-in-progress: false` (was `true` until issue #234: a cancelled `tofu apply` strands its state lock and leaves untracked resources; GitHub still keeps only the newest pending run) |
| Auth | WIF (`google-github-actions/auth@v3`, SHA-pinned in `.github/actions/pr-env-tofu-init`) as deployer SA; infra secrets are repo-level, with no GitHub Environment gate (amended by PR #70, "drop pr-preview GitHub Environment"; fork safety comes from `pull_request` + the head-repo guard + the external-contributor approval setting, see spec Assumptions › Fork policy). Jobs are split by trust (021 FR-E4/FR-E5; PR #388 then part 2). Only `provision` and `cleanup` have `id-token: write`, the WIF auth and the infra secrets (on the steps that use them), and neither runs `npm`/`npx`. `build-web` and `e2e` run the PR's packages with no `id-token`, no cloud auth and no secret. `deploy-web` holds only the Cloudflare token. The workflow's default `permissions` is empty, and `.github/scripts/assert-secret-scoping.py` enforces all of this |

**Jobs of `pr-env` (each a needed gate; a failure fails the PR check and triggers `cleanup`, FR-009):**
1. `provision` (check `Provision + validate (pr-<n>)`; WIF; no package code). Steps:
   - `build-image`: `docker build` + push `<region>-docker.pkg.dev/<project>/images-dev/nekohoa-api:pr-<n>-<sha>` (Artifact Registry; amended 2026-10-28 by PR #242, was Docker Hub `sakurapatch/nekohoa-api`).
   - Clear a stale state lock (`scripts/pr-env-clear-stale-lock.sh`: only a lock ≥ 45 min old, conditional on its generation; it runs before init, which needs the lock when no state exists yet).
   - `tofu init -lock-timeout=5m -backend-config=prefix=state/pr/<n>`.
   - Reap untracked leftovers of a killed apply (`scripts/pr-env-reap.sh` with `ONLY_UNTRACKED=true`).
   - Generate this run's per-PR scheduler secret (`openssl rand`), then `tofu apply -auto-approve -lock-timeout=5m` (D1/D2; self-healing added by issue #236).
   - `audit`: the PR's Neon branch must be a child of `pr-base` (no production data, FR-011/SC-009).
   - `stripe-webhook`: create the test webhook and write the `pr-<n>-stripe-webhook` secret (D9).
   - `deploy`: `gcloud run deploy` the PR image, image only (tofu creates the service with a placeholder image).
   - `health`: poll `<api_url>/health` (≤300s) for migrations+seed.
   - `reachability`: the per-PR Neon host and `aws s3 ls` of the per-PR R2 bucket (US1 infra evidence).
   - Outputs: `api_url`. The scheduler secret goes to `e2e` as the 1-day `pr-scheduler-secret` artifact (masked, never in an `env:` block, so it is never printed).
2. `build-web` (no cloud auth, no secrets): `npm ci` + Angular build with the PR API base URL + CSP stamp, uploaded as the `pr-web-dist` artifact.
3. `deploy-web` (Cloudflare token only, no checkout): the SHA-pinned `cloudflare/wrangler-action` runs `pages deploy --branch=pr-<n>` on the downloaded artifact (D5).
4. `e2e` (no cloud auth; only this PR env's scheduler secret, read from the artifact and masked): Cypress (`CYPRESS_BASE_URL`/`DEV_API_BASE_URL`) then Playwright (`PLAYWRIGHT_BASE_URL`/`PLAYWRIGHT_API_URL`).
5. `report` (always): upsert a sticky PR comment with the `{api, web}` URLs and status.
6. `cleanup` (on failure; WIF; no package code): deregister the Stripe webhook, then `tofu destroy`.

**Postconditions**: on success the PR shows a passing check + env URLs; on any failure the
check fails clearly and no billable resources are left (provision is rolled back / swept). The rollback
deregisters the Stripe test webhook, which no state tracks, before `tofu destroy -lock-timeout=5m`.

## `pr-env-teardown.yml` — destroy on close/merge

| Aspect | Value |
|--------|-------|
| Trigger | `pull_request` types `[closed]` (merge or close) |
| Guard | same head-repo guard |
| Concurrency | `group: pr-env-${{ github.event.number }}` (serialize vs provision) |

**Steps (idempotent, best-effort each, FR-006, SC-004 ≤30 min):**
clear a stale state lock (before `tofu init`) → delete Stripe webhook → empty the R2 bucket →
`tofu destroy -lock-timeout=5m`
prefix `state/pr/<n>` → delete the state objects **only if the destroy succeeded** → delete every Pages
`pr-<n>` deployment (all pages). A failure alerts `DEPLOY_ALERT_WEBHOOK_URL`; the kept state is retried by
the sweep (issue #236: deleting state after a failed destroy orphaned PR 217's resources). Teardown does not prune
per-PR image tags. The `images-dev` Artifact Registry cleanup policy deletes `pr-` tags after 14 days (PR #242).

## `pr-env-sweep.yml` — reclaim orphans + inactive (FR-007/008)

| Aspect | Value |
|--------|-------|
| Trigger | `schedule: cron "13 7 * * *"` + `workflow_dispatch` |

**Logic** — enumerate `state/pr/*` prefixes (an empty listing is a clean exit); per PR number:
- PR closed/merged but env present → `tofu destroy` (orphan; SC-005).
- PR open, last commit > 7 days ago → `tofu destroy` + comment "reclaimed; rebuilds on next push" (FR-007).
- Before each destroy, clear a stale state lock (`CHECK_LIVE_RUNS=true`: kept while a `pr-env`,
  teardown or repair run for that PR is unfinished, because the sweep is outside the `pr-env-<n>` group;
  the three workflows end their `run-name` in `(pr-<n>)` so a run can be matched to its PR, and an
  untagged unfinished run counts for every PR). The state is
  deleted only after a successful destroy; a failed one fails the run and is retried next time.
- Verify the `pr-base` Neon branch (`NEON_PR_BASE_BRANCH_ID`) exists; if it is missing, log an `::error::` annotation (the step does not fail the run). Recreating and re-seeding `pr-base` is a manual operator step (`scripts/create-pr-base.sh`, then seed it and update the secret): the sweep alerts rather than self-heals because seeding is app-driven (implemented this way since PR #70).
- Audit by name (`scripts/pr-env-audit.sh`, tested by `scripts/tests/pr-env-ops.test.sh`): every
  `nekohoa-api-pr-<n>` service, `pr-<n>-*` secret, Neon `pr-<n>` branch and `nekohoa-pr-<n>-documents`
  bucket whose PR has no `state/pr/<n>` prefix. An open PR's are a warning, since its next `pr-env` run
  reaps them.
- Reap a closed PR's by name in the same run (amended by PR #298): at most 3 PRs a run, each only after
  `scripts/pr-env-policy-gate.sh preflight` passes (kill switch P1 `OPS_AUTOMATION=on`, no live run P4,
  PR closed at least 24 h P5), then a dry run of `scripts/pr-env-reap.sh`, the plan check
  (`check-plan`, P7), the real reap and a comment on the PR. The run fails if a reap's dry run fails or
  a re-audit afterwards still finds a closed PR's orphans, and a failure is also commented on the open `ops-log` issue.

**Guarantee**: after a sweep, zero resources labeled `pr-env=true` belong to a closed PR, or the run
fails and names them.

## `pr-env-repair.yml` — manual repair of one PR's environment (issue #234)

| Aspect | Value |
|--------|-------|
| Trigger | `workflow_dispatch` on `main` only: `pr_number`, `action` (`diagnose`, `unlock`, `destroy`, `reap`, `verify`), `lock_id`, `dry_run` (default `true`). The `allow_open_pr` input was removed by PR #298 |
| Run name | `pr-env-repair <action> dry_run=<bool> (pr-<n>)`: the policy gate matches live runs by the `(pr-<n>)` suffix and counts `dry_run=false` runs for P3 |
| Jobs | `diagnose` always: read-only, WIF as `nekohoa-agent-ro-dev`, read-only provider tokens, no approval. `repair` for a real change or a destroy dry run: the deployer SA and CI's tokens, after the policy gate `scripts/pr-env-policy-gate.sh` passes (amended by PR #298; it replaces the operator approval). `environment: ops` stays, to limit the job to `main` and scope its secrets, with no required reviewer |
| Policy gate | `preflight` before any credential is minted: P1 kill switch (repo variable `OPS_AUTOMATION` exactly `on`), P3 at most 3 write dispatches in 24 h, P4 (writes) no other unfinished `pr-env`, teardown or repair run for the PR, P5 `destroy`/`reap` only on a closed PR, P8 the dispatcher has write access. P6 (`unlock`) and P7 (`check-plan`: a dry run's plan deletes only this PR's per-PR names, at most 10, for a reap, or only addresses inside `module.pr_environment` for a destroy) run next to what they check. A refusal changes nothing and fails the run |
| Concurrency | `repair` only: `group: pr-env-<n>`, `cancel-in-progress: false` (serialises with provision and teardown) |

**Actions**: `diagnose` lists the state objects and every per-PR resource by exact name
(`scripts/pr-env-reap.sh` with `DRY_RUN=true`), never running `tofu`. `unlock` removes
`state/pr/<n>/default.tflock` only if `lock_id` is its generation and it is ≥ 45 min old. `destroy` plans and
applies a destroy from the existing state and deletes the state only if it succeeded. `reap` deletes the
leftovers no state tracks, by exact name and label (`scripts/pr-env-reap.sh`, tested by
`scripts/tests/pr-env-reap.test.sh`). `destroy` and `reap` refuse an open PR (P5). `verify` (added by PR #246) runs `scripts/pr-env-verify-ro.sh` (tested by `scripts/tests/pr-env-verify-ro.test.sh`) in the `diagnose` job only, with no approval. Every read by the read-only identities must work, and every write or secret read must be refused. `pr_number` is ignored (pass 0).
Design and runbook: `docs/handoffs/2026-10-26-agent-cloud-access.md`.
