# `infra/` — Declarative environment provisioning (OpenTofu)

<!-- REPOWISE:START section=infra-overview -->
This tree provisions, declaratively with **OpenTofu (≥ 1.8)**, the entire cloud environment that the
[`009-dev-auto-deploy`](../specs/009-dev-auto-deploy/) pipeline deploys into. Nothing it depends on is
created by hand. A single reusable module, [`modules/environment`](./modules/environment), defines one
environment; per-environment directories ([`environments/dev`](./environments/dev),
[`prod`](./environments/prod), and a [`staging`](./environments/staging) skeleton) instantiate it with their own inputs and an isolated GCS
state prefix.

Per environment the module provisions:

- **Neon** — project / `dev` branch / database / role, and assembles the **pooled .NET keyword**
  connection string consumed as `ConnectionStrings__DefaultConnection`.
- **Google Cloud Run** (`nekohoa-api-${env_name}`, e.g. `nekohoa-api-dev`) — scale-to-zero, port
  8080, `ASPNETCORE_ENVIRONMENT` from input, `/health` probes, the 10 Secret Manager refs, a runtime
  service account, and `allUsers` invoker. The container image is **pipeline-owned** (`ignore_changes`).
- **Artifact Registry** (`images-${env_name}`) — the Docker repository CI pushes the backend image to
  (deployer SA as writer, via WIF) and Cloud Run pulls from. Per-PR `pr-*` tags are deleted after 14
  days. Cloud Run no longer pulls from Docker Hub: its `mirror.gcr.io` path rate-limits uncached tags.
- **Secret Manager** — ten `dev-*` secrets: `dev-db-connection`, auto-wired from Neon, the eight operator
  secrets, and the optional `dev-anthropic-api-key`, which holds `unset` until someone
  [adds a key](../specs/033-document-knowledge/quickstart.md#switch-on-ai-conversion).
- **IAM / Workload Identity Federation** — runtime + deployer service accounts and a repo-scoped WIF
  pool/provider so this GitHub repo deploys without long-lived keys.
- **Cloudflare** — Pages project `nekohoa-${env_name}`, the R2 documents bucket, and the
  `dev.nekohoa.com` / `api-dev.nekohoa.com` DNS records.
- **Cloud Scheduler** — six `POST`s to the API. Hourly: `nekohoa-arc-sweep-${env_name}` (spec 027) calls
  `/api/v1/architectural/jobs/sweep`, and `nekohoa-document-conversion-${env_name}` (spec 033) calls
  `/api/v1/documents/jobs/convert`, and `nekohoa-payments-reconcile-${env_name}` (spec 006) calls
  `/api/v1/payments/jobs/reconcile`. Twice an hour: `nekohoa-community-send-posts-${env_name}` (spec 040) calls
  `/api/v1/community/jobs/send-posts`. Daily at 11:11, 13:11 and 21:11 UTC: `nekohoa-payments-post-dues-${env_name}`
  (spec 039) calls `/api/v1/payments/jobs/post-dues`. Daily at 14:41 and 22:41 UTC:
  `nekohoa-payments-run-drafts-${env_name}` (spec 006) calls `/api/v1/payments/jobs/run-drafts`. All are
  authenticated by the `X-Scheduler-Secret` header, which takes the operator `scheduler-secret` value from
  tfvars / `TF_VAR_OPERATOR_SECRETS`. To rotate it, change the value there, not out-of-band. A plain apply ignores
  the new value (`ignore_changes` in `modules/environment/secrets.tf`), so apply once with
  `-replace='module.environment.google_secret_manager_secret_version.operator["scheduler-secret"]'`, then
  deploy a new API revision, because running instances keep the old value. PR environments get none of the jobs.

The one-time **state bucket** is created by [`bootstrap/state-bucket`](./bootstrap/state-bucket)
(local state) to resolve the backend chicken-and-egg. Two workflows wrap the lifecycle:
`infra-plan.yml` (plan-only on PRs touching `infra/`) and `infra-apply.yml` (apply on merge). Prod is
promoted by `prod-promote.yml` behind automated gates, with no reviewer, and is off until it is switched on.

**Every resource name/value is pinned to the
[009 environment matrix](../specs/009-dev-auto-deploy/contracts/environment-matrix.md);** a mismatch
breaks the pipeline.
<!-- REPOWISE:END -->

## Operator runbook

The full step-by-step is in [`specs/010-dev-env-iac-opentofu/quickstart.md`](../specs/010-dev-env-iac-opentofu/quickstart.md).
In short:

1. **Bootstrap** the state bucket once — [`bootstrap/state-bucket`](./bootstrap/state-bucket).
2. **Configure** `environments/dev`: copy `terraform.tfvars.example` → `terraform.tfvars` (gitignored)
   and set `bucket`/`prefix` in `backend.tf`, plus the same bucket as the module's `state_bucket` input in
   `main.tf` (the deployer SA is granted `roles/storage.objectAdmin` on it so CI can read and write state).
3. **Apply** twice for the cert flip: grey-cloud (`api_dns_proxied = false`) → wait for the Cloud Run
   domain-mapping cert → proxied (`api_dns_proxied = true`).
4. **Wire GitHub** from `tofu output` (see
   [`contracts/github-actions-wiring.md`](../specs/010-dev-env-iac-opentofu/contracts/github-actions-wiring.md)).
5. Set `DEV_DEPLOY_ENABLED=true` **last**.
6. After the first deploy, create the first **Company Administrator** — see
   [First Company Administrator](#first-company-administrator-setup-step-spec-030).

## First Company Administrator (setup step, spec 030)

The first Company Administrator of a deployment is created by a one-time command-line step built
into the API image ([030 FR-038](../specs/030-company-administration/spec.md);
[contract](../specs/030-company-administration/contracts/company.md#setup-step-command-line-never-http-fr-038)).
It never runs through an HTTP endpoint and is allowed in every environment, because it is the
operator path. It applies pending migrations first.

```text
dotnet HOAManagementCompany.dll --grant-company-admin <email> [--company-name "<name>"]
dotnet HOAManagementCompany.dll --grant-company-admin <email> --recover
```

| Situation | What the step does |
|-----------|--------------------|
| No live Company Administrator grant | If `<email>` has an account, grants it the role (`Source = Setup`), logs `CompanyAdminChange Actor=setup Change=Granted` and prints `Granted Company Administrator to <userId>.` Otherwise emails a Company Administrator invitation (72 hours, single use, bound to that email) and prints `Invitation sent; it expires <time UTC>.` |
| A live grant exists, without `--recover` | Prints `A Company Administrator already exists; nothing changed.`, writes nothing and exits 0, so re-running it is safe. |
| A live grant exists, with `--recover` | For when every Company Administrator is unavailable or compromised. Grants or invites as above with `Source = Recovery`, logs `CompanyAdminChange Change=Recovery`, and emails every current Company Administrator (`co_admin_recovery`, queued through the outbox). |

`--company-name` sets the management company's name, which emails and the company sign-in page use.

| Exit code | Meaning |
|-----------|---------|
| `0` | Done, including "nothing changed". |
| `1` | Failure, e.g. a database error or the invitation email couldn't be sent. Fix the cause and run it again; a re-run resends the same invitation with a new link. |
| `2` | Bad arguments, e.g. a missing or invalid email or an empty `--company-name`. The reason is printed. |

`--keep-invitation` leaves an invitation alone that was sent and hasn't expired. Production's promotion uses it, so
there the step needs nobody: see [Production](#production-spec-046).

**Deployed environments.** Run the step as a **Cloud Run job execution of the service image** with
these arguments. The image's entrypoint is `dotnet HOAManagementCompany.dll`, so the arguments pass
straight through. The job needs the same `ASPNETCORE_ENVIRONMENT`, Secret Manager references and
runtime service account as the environment's `nekohoa-api-${env_name}` service, because the step
connects to the database and sends email. This tree does **not** provision the job; create it once
per environment from the service's current image before executing it. Then:

```bash
gcloud run jobs execute <service>-admin-setup --region <region> \
  --args="--grant-company-admin,owner@example.com"

# Recovery mode
gcloud run jobs execute <service>-admin-setup --region <region> \
  --args="--grant-company-admin,owner@example.com,--recover"
```

What the step printed is in the execution's logs; a non-zero exit code fails the execution. Locally,
run `dotnet run --project HOAManagementCompany -- --grant-company-admin owner@example.com` (see
[030 quickstart](../specs/030-company-administration/quickstart.md#the-setup-step-first-company-administrator-fr-038)).

## Production's database: backup and restore (spec 046)

While the repository variable `PROD_BACKUPS` is `on`, `prod-backup.yml` backs up the database each day and before
each promotion. Every backup is restored into a throwaway database and compared before it is stored in
`gs://<project>-db-backups`, where it stays for 35 days and can't be deleted in its first 7.

For a loss within Neon's history (6 hours on the smallest plan), restore in Neon itself: it loses less. Otherwise
restore a backup into a **new, empty** database, because the script refuses any other, and then point the API at it:

```bash
# A folder outside this repository: the file has every resident's data. Delete it afterwards.
backup="$(mktemp -d)"
gcloud storage cp "gs://<project>-db-backups/<name>.dump*" "$backup/"
# DATABASE is the connection string in the secret prod-db-connection, with the new database's name.
docker run --rm -e DATABASE -v "$backup:/work:ro" -v "$PWD/scripts:/scripts:ro" postgres:17 \
  bash /scripts/db-restore.sh /work/<name>.dump
# Then add the new connection string as a version of prod-db-connection, and start a new revision of the API.
```

`db-restore-rehearsal.yml` runs the same scripts on seeded data, on pull requests that change the database.

## Layout

| Path | Purpose |
|------|---------|
| `bootstrap/state-bucket/` | One-time, local-state bootstrap of the versioned GCS state bucket + GCP API enablement. |
| `modules/environment/` | The single reusable environment definition (Neon + Cloud Run + Artifact Registry + IAM/WIF + Secrets + Cloudflare + the Cloud Scheduler jobs). |
| `environments/dev/` | Dev instantiation: backend prefix `state/dev`, tfvars, module block, and the account-level PR-environment billing budget (`budget.tf`, 013 SC-008). |
| `environments/staging/` | Reuse skeleton (not applied) proving Staging/Prod need no module edits. |
| `environments/prod/` | Production (spec 046), not applied yet: its own state bucket, a sign-in rule for `main` and the GitHub Environment `prod`, the setup job, email, and the database backup bucket. Pull requests validate and test it without credentials. |
| `modules/pr-environment/` | One PR's environment (013): Neon branch `pr-<n>` forked from `pr-base`, R2 bucket `nekohoa-pr-<n>-documents`, Cloud Run `nekohoa-api-pr-<n>`, and the `pr-<n>-db-connection` / `pr-<n>-stripe-webhook` / `pr-<n>-scheduler-secret` secrets. Reuses Dev's GCP project, Neon project, runtime service account and the other six operator secrets. |
| `environments/pr/` | Per-PR root (013): one root serves every PR, with state prefix `state/pr/<n>` supplied at `tofu init -backend-config`. |

> Never commit `*.tfvars` (except `*.example`), `*.tfstate*`, or `*.tfplan` — see `.gitignore`.

## CI/CD (`.github/workflows/`)

| Workflow | Trigger | What it does |
|----------|---------|--------------|
| `infra-plan.yml` | PR touching `infra/**` | WIF auth → `fmt -check` / `init` / `validate` / `plan` for `environments/dev`, posts the plan to the PR. **No live changes** (SC-007). Validates and tests `environments/prod` without credentials. |
| `infra-apply.yml` | push to `main` touching `infra/**` | WIF auth → `apply` for `environments/dev` **automatically**. |
| `prod-promote.yml` | daily, or by hand | While `PROD_OPS_AUTOMATED` is `on`: promotes the newest proven commit to Production, infrastructure included. See [Production](#production-spec-046). |

Neither workflow plans or applies the per-PR root. `pr-env.yml` provisions it, `pr-env-teardown.yml`
destroys it when the PR closes, `pr-env-sweep.yml` reclaims orphaned or inactive ones daily (see
[013 contracts/workflows.md](../specs/013-ephemeral-pr-envs/contracts/workflows.md)), and
`pr-env-repair.yml` is the manually dispatched repair path (issue #234).

`prod-backup.yml` and `db-restore-rehearsal.yml` are described under
[Production's database](#productions-database-backup-and-restore-spec-046).

### Required GitHub configuration

**Repository secrets** (consumed by both workflows, except `DEPLOY_ALERT_WEBHOOK_URL` and
`TF_VAR_OPERATOR_SECRETS`, which only `infra-apply.yml` gets; `infra-plan.yml` plans with placeholders
for those two, 021 FR-E3): `GCP_WIF_PROVIDER`, `GCP_DEPLOY_SERVICE_ACCOUNT`,
`GCP_PROJECT_ID`, `NEON_API_KEY`, `CLOUDFLARE_API_TOKEN`, `CLOUDFLARE_ACCOUNT_ID`,
`CLOUDFLARE_ZONE_ID`, `DEPLOY_ALERT_WEBHOOK_URL`, `TF_VAR_BILLING_ACCOUNT_ID` (the GCP billing account,
`XXXXXX-XXXXXX-XXXXXX`, that the 013 PR-environment budget in `environments/dev/budget.tf` is created
under), and `TF_VAR_OPERATOR_SECRETS` (a **JSON object** of
the eight operator secret values, e.g. `{"jwt-secret":"…","sentry-dsn":"…",…}`, and optionally
`anthropic-api-key`, which is read only when that secret is first created; add a secret version afterwards). The first two come
straight from `tofu output` (`wif_provider`, `deployer_service_account`).

**Repository variable** (consumed by both workflows): `STRIPE_PUBLISHABLE_KEY`, the non-secret
`pk_test_…` key. It is passed as `TF_VAR_stripe_publishable_key` and set on Cloud Run as
`Stripe__PublishableKey`; the API refuses to start without it.

**The edge rule.** After each apply, `scripts/edge-rule.sh` sets this environment's own rule in the Cloudflare
zone, and leaves the rules of other environments alone. A token without the Transform Rules permission gives a
warning, and everything else still applies. After an apply by hand, run
`tofu output -json edge_rule | ../../../scripts/edge-rule.sh` with `CLOUDFLARE_API_TOKEN` and `CLOUDFLARE_ZONE_ID`
set. To rotate the secret, apply once with
`-replace='module.environment.google_secret_manager_secret_version.edge'`, run the script if you applied by hand,
and deploy a new API revision right after: until then the API doesn't know the new value, and signed-out callers
share one limit.

> These wire the **infra workflows** (which run OpenTofu). They are separate from the **009 deploy**
> secrets/variables an operator sets from `tofu output` (see
> [`contracts/github-actions-wiring.md`](../specs/010-dev-env-iac-opentofu/contracts/github-actions-wiring.md)).

## Production (spec 046)

`prod-promote.yml` runs each day and stops at once unless the repository variable `PROD_OPS_AUTOMATED` is exactly
`on`. Then it takes the newest commit that ran for 24 hours in the proving environment without a failure after it,
plans Production, refuses a plan that would delete data, applies it, backs up the database, starts the new version
without traffic, checks it, gives it the traffic, watches it for 15 minutes, deploys the web app and reports on the
ops log. If the watch goes wrong, the traffic goes back and that commit isn't tried again. A newer one is.

- **Stop it:** set `PROD_OPS_AUTOMATED` to anything else. Production stays as it is, and the daily backups go on.
  A promotion that is running stops at its next job; cancel the run to stop it at once. Traffic then goes back.
- **Try a commit again** that was rolled back: remove the tag `rejected` from the service `nekohoa-api-prod`.
- **Nobody approves anything.** `.github/scripts/assert-prod-guarded.py` checks on each pull request that these
  workflows stay the only ways into Production, and its cloud account accepts nothing but a job on `main` in the
  GitHub Environment `prod`.

### What the workflows read

The GitHub Environment `prod` has **Deployment branches: `main` only** and no reviewers. Its **secrets**:

| Secret | Value |
|---|---|
| `PROD_GCP_PROJECT_ID` | Production's own Google Cloud project |
| `PROD_GCP_WIF_PROVIDER`, `PROD_GCP_DEPLOY_SERVICE_ACCOUNT` | the outputs `wif_provider` and `deployer_service_account` of the first apply |
| `PROD_NEON_API_KEY` | a Neon API key |
| `PROD_CLOUDFLARE_API_TOKEN`, `PROD_CLOUDFLARE_ACCOUNT_ID`, `PROD_CLOUDFLARE_ZONE_ID` | as for Dev, with a token of its own |
| `PROD_TF_VAR_OPERATOR_SECRETS` | read only when a secret is created (see [below](#changing-a-secret-later)). A JSON object with the keys of `operator_secrets` in [`terraform.tfvars.example`](./environments/prod/terraform.tfvars.example) |
| `PROD_FIRST_ADMIN_EMAIL` | who is invited as the first Company Administrator. Optional |

**Repository variables**, which aren't secret:

| Variable | Value |
|---|---|
| `PROD_STRIPE_PUBLISHABLE_KEY` | `pk_live_…`, or `pk_test_…` to try Production without real money. It has to match the secret key |
| `PROD_SES_FROM_EMAIL` | the sender of Production's email. Optional; without it there is no email and no first administrator |
| `PROD_SOAK_ENVIRONMENT` | `dev` while there is no Staging. Without it, only commits that reached Staging count, and there are none |
| `PROD_BACKUPS` | `on` from the first promotion |
| `PROD_OPS_AUTOMATED` | `on`, last |
| `PROD_SES_REGION`, `PROD_NEON_HISTORY_SECONDS`, `PROD_SENTRY_WEB_DSN` | optional: another SES region than `us-east-1`, a longer database history than 6 hours, and a Sentry project of its own for the web app |

### Changing a secret later

`PROD_TF_VAR_OPERATOR_SECRETS` is only read when a secret is created, and a change of it has no effect afterwards.
Add a version instead. The next version of the API that starts reads it:

```bash
printf '%s' "$NEW_VALUE" | gcloud secrets versions add prod-<name> --data-file=- --project <project>
```

**Not `scheduler-secret`:** the scheduled jobs send the value that OpenTofu knows, so a version added by hand would
stop all of them, dues and automatic payments included. Change it in `terraform.tfvars` and in
`PROD_TF_VAR_OPERATOR_SECRETS`, and then run this in `infra/environments/prod`, as for the first apply. Afterwards
start the running version again as in step 3 below, without the line for the Stripe key, and give it the traffic.

```bash
tofu apply -replace='module.environment.google_secret_manager_secret_version.operator["scheduler-secret"]'
```

**From Stripe's test keys to the live ones.** Do this before anyone has paid, because test customers don't exist in
live mode, and only while the newest comment on the ops log says that Production is on a commit. The API refuses to
start with a live and a test key together, so until step 3 has finished, new instances of the running version can't
start. Do steps 2 to 4 in one go:

1. Change the variable `PROD_STRIPE_PUBLISHABLE_KEY` to the live key.
2. Add versions of `prod-stripe-secret-key` and `prod-stripe-webhook-secret` with the live values, as above.
3. Start the running version again with the matching key. `<commit>` is the full commit from that comment. Leave the
   image in: without it, `gcloud` records the image without its commit, and promotions stop.

   ```bash
   gcloud run services update nekohoa-api-prod --no-traffic --region <region> --project <project> \
     --image "<region>-docker.pkg.dev/<project>/images-prod/nekohoa-api:<commit>" \
     --update-env-vars "Stripe__PublishableKey=<key>"
   ```
4. Give it the traffic, by its name from the output of step 3:
   `gcloud run services update-traffic nekohoa-api-prod --to-revisions <name>=100 --region <region> --project <project>`
5. The web app still has the test key, so nobody can pay by card until it is built again:
   `gcloud run services update-traffic nekohoa-api-prod --remove-tags live --region <region> --project <project>`,
   and then start `prod-promote.yml` by hand. If its gate refuses, the next promotion that goes through does it.

If step 3 fails, go back: add the test values as new versions of the two secrets, change the variable back, and do
step 3 again with the test key. Without that, the service keeps the live key in its settings, and no promotion can
start a version.

### The first apply

The workflows sign in with an identity that the first apply creates, so that one runs on a person's computer, with
their Google sign-in. The state bucket's name has to be `<project>-tfstate`.

```bash
gcloud auth application-default login
cd infra/bootstrap/state-bucket
tofu init && tofu workspace new prod   # its own local state, next to Dev's
tofu apply -var gcp_project_id="<project>" -var bucket_name="<project>-tfstate"

cd ../../environments/prod
cp terraform.tfvars.example terraform.tfvars   # gitignored; fill it in
tofu init -backend-config="bucket=<project>-tfstate"
tofu apply
tofu output
```

`nekohoa.com` must not have another DNS record for `nekohoa.com` or `api.nekohoa.com`, and Google must know that the
same Google account owns the domain, as for Dev. Until the first promotion has finished, the addresses show a
placeholder.
