# Phase 1 Data Model: Provisioned Resources & Module Interface

**Feature**: 010-dev-env-iac-opentofu | **Date**: 2026-06-13

This feature has no application database schema. The "data model" is the **graph of provisioned
cloud resources** and the **module's input/output interface**. All resources are created by the
`environment` module and instantiated per environment.

## Resource inventory (per environment instantiation)

### Neon (provider `kislerdm/neon`)

| Resource | Key attributes | Notes |
|----------|----------------|-------|
| `neon_project` | `name = "nekohoa-${env}"`, `region_id` | one project per env (isolation, §10) |
| `neon_branch` | `name = "dev"`, `project_id` | the environment's branch |
| `neon_database` | `name = "nekohoa"`, `owner_name = role` | |
| `neon_role` | `name`, generated `password` (sensitive) | role/password feed the conn string |
| `neon_endpoint` | `read_write`, `pooler_enabled = true`, `pooler_mode = "transaction"` | its host with `-pooler` inserted is the pooled host |
| *(derived)* pooled endpoint host | `*-pooler` host | used to build the .NET keyword string |

### Google Cloud (providers `google` / `google-beta`)

| Resource | Key attributes | FR |
|----------|----------------|----|
| `google_cloud_run_v2_service.api` | name `nekohoa-api-${env_name}`, region var, min-instances 0, port 8080, `ASPNETCORE_ENVIRONMENT=var.aspnet_environment` (Dev), `/health` probes, secret env refs, runtime SA | FR-005/006/008 |
| `google_cloud_run_v2_service_iam_member.public` | `roles/run.invoker` → `allUsers` | unauthenticated |
| `google_cloud_run_domain_mapping.api` | host `api-dev.nekohoa.com` (only when `enable_api_domain`) | FR-018 |
| `google_cloud_scheduler_job.arc_sweep` | `nekohoa-arc-sweep-${env_name}`, hourly (`7 * * * *`) POST `<service uri>/api/v1/architectural/jobs/sweep` with `X-Scheduler-Secret` | 027 |
| `google_cloud_scheduler_job.document_conversion` | `nekohoa-document-conversion-${env_name}`, hourly (`37 * * * *`) POST `<service uri>/api/v1/documents/jobs/convert` with `X-Scheduler-Secret` | 033 |
| `google_cloud_scheduler_job.community_send_posts` | `nekohoa-community-send-posts-${env_name}`, twice an hour (`1,31 * * * *`) POST `<service uri>/api/v1/community/jobs/send-posts` with `X-Scheduler-Secret` | 040 |
| `google_cloud_scheduler_job.payments_post_dues` | `nekohoa-payments-post-dues-${env_name}`, three times daily (`11 11,13,21 * * *`) POST `<service uri>/api/v1/payments/jobs/post-dues` with `X-Scheduler-Secret` | 039 |
| `google_cloud_scheduler_job.payments_run_drafts` | `nekohoa-payments-run-drafts-${env_name}`, twice daily (`41 14,22 * * *`) POST `<service uri>/api/v1/payments/jobs/run-drafts` with `X-Scheduler-Secret` | 006 |
| `google_cloud_scheduler_job.payments_reconcile` | `nekohoa-payments-reconcile-${env_name}`, hourly (`52 * * * *`) POST `<service uri>/api/v1/payments/jobs/reconcile` with `X-Scheduler-Secret` | 006 |
| `google_service_account.runtime` | `…-run-dev@` | FR-009 |
| `google_service_account.deployer` | `…-deploy-dev@` | FR-010 |
| `google_secret_manager_secret_iam_member.runtime[*]` | `roles/secretmanager.secretAccessor` per secret → runtime SA | FR-009 |
| `google_project_iam_member.deployer_run_admin` | `roles/run.admin` → deployer SA | FR-010 |
| `google_project_iam_member.deployer_owner` | `roles/owner` → deployer SA (FR-010 deviation: CI runs `tofu apply` of the whole environment) | FR-010 |
| `google_storage_bucket_iam_member.deployer_state` | `roles/storage.objectAdmin` on `var.state_bucket` → deployer SA (CI reads/writes remote state) | FR-020 |
| `google_service_account_iam_member.deployer_sa_user` | `roles/iam.serviceAccountUser` on runtime SA → deployer SA | FR-010 |
| `google_iam_workload_identity_pool.github` | pool id `github-pool-${env_name}` (Dev: `github-pool-dev`); provider id `github-provider` | FR-011 |
| `google_iam_workload_identity_pool_provider.github` | OIDC issuer, attr map, condition `repository=="nbon12/hoa_management_system"` | FR-011/012 |
| `google_service_account_iam_member.wif_deployer` | `roles/iam.workloadIdentityUser` → `principalSet:.../attribute.repository/<repo>` | FR-012 |
| `google_secret_manager_secret.*` (×10) | IDs `${secret_prefix}-…` (Dev → the exact `dev-*` IDs) | FR-013 |
| `google_secret_manager_secret_version.db_connection` | payload = Neon keyword string | FR-014 |
| `google_secret_manager_secret_version.<8 operator secrets>` | payload from tfvars; `ignore_changes=[secret_data]` | FR-015 |
| `google_secret_manager_secret_version.optional` | `anthropic-api-key`: payload from tfvars, else `unset`; `ignore_changes=[secret_data]` | 033 |
| `google_artifact_registry_repository.images` | `images-${env_name}` (DOCKER), region var; deletes `pr-*` tags after 14 days | FR-007 (PR #242) |
| `google_artifact_registry_repository_iam_member.deployer_writer` | `roles/artifactregistry.writer` → deployer SA | FR-010 |

### Cloudflare (provider `cloudflare`)

| Resource | Key attributes | FR |
|----------|----------------|----|
| `cloudflare_pages_project.frontend` | name `nekohoa-dev`, `production_branch="main"` | FR-016 |
| `cloudflare_pages_domain.frontend` | `dev.nekohoa.com` attached to Pages | FR-018 |
| `cloudflare_r2_bucket.documents` | Dev documents bucket | FR-017 |
| `cloudflare_record.frontend` | `dev.nekohoa.com` CNAME → Pages, proxied | FR-018 |
| `cloudflare_record.api` | `api-dev.nekohoa.com` CNAME → `ghs.googlehosted.com`, `proxied=var.api_dns_proxied` | FR-018/019 |

### State backend (GCS) — provisioned by bootstrap

| Resource | Key attributes | FR |
|----------|----------------|----|
| `google_storage_bucket.tfstate` | versioned, UBLA on; backends use `prefix="state/<env>"` | FR-020/031 |
| `google_project_service.*` | enable run/secretmanager/iam/iamcredentials/sts/storage, cloudresourcemanager/serviceusage (010 deviation), billingbudgets (013), cloudscheduler (027), artifactregistry (PR #242) APIs | bootstrap |

## Dependency edges (apply order)

```
bootstrap: APIs enabled → tfstate bucket  (local state, run once)
   ↓ (operator points env backend at the bucket)
neon_project → neon_branch → {neon_database, neon_role}
neon_role(+pooled host) ──┐
                          ├─► secret_version.db_connection ─► secret.dev-db-connection
runtime SA ───────────────┴─► cloud_run_v2_service (secret env refs) ─► domain_mapping ─► cloudflare_record.api
deployer SA ─► {run.admin, iam.serviceAccountUser(runtime SA)}
WIF pool → WIF provider → wif_deployer binding (deployer SA)
cloudflare: pages_project → pages_domain(dev.nekohoa.com); r2_bucket; record.frontend
```

## Module interface (`infra/modules/environment`)

### Inputs (`variables.tf`)

| Variable | Type | Example (Dev) | Sensitive |
|----------|------|---------------|-----------|
| `env_name` | string | `"dev"` | no |
| `aspnet_environment` | string | `"Dev"` (maps dev→Dev, staging→Staging, prod→**Production**) | no |
| `secret_prefix` | string | `"dev"` (Dev resolves the literal `dev-*` IDs; FR-013/029) | no |
| `gcp_project_id` | string | `"nekohoa"` | no |
| `state_bucket` | string | `"nekohoa-dev-tfstate"` (must equal the `backend.tf` bucket) | no |
| `gcp_region` | string | `"us-central1"` | no |
| `github_repository` | string | `"nbon12/hoa_management_system"` | no |
| `frontend_domain` | string | `"dev.nekohoa.com"` | no |
| `api_domain` | string | `"api-dev.nekohoa.com"` | no |
| `enable_api_domain` | bool | module default `false`; Dev root default `true` (needs one-time Google domain verification, FR-018) | no |
| `api_dns_proxied` | bool | `false` → `true` (step 2); Dev root now defaults `true` | no |
| `stripe_publishable_key` | string | `"pk_test_…"` (plain env var `Stripe__PublishableKey`, FR-006) | no |
| `container_image` | string | `"us-docker.pkg.dev/cloudrun/container/hello"` (default; Google's public sample, used for the first create only and ignored after; PR #242) | no |
| `neon_region_id` | string | `"aws-us-east-1"` | no |
| `neon_api_key` | string | — | **yes** |
| `cloudflare_api_token` | string | — | **yes** |
| `cloudflare_account_id` | string | — | no |
| `cloudflare_zone_id` | string | — | no |
| `operator_secrets` | map(string) | jwt/sentry/stripe/storage/scheduler values | **yes** |
| `deploy_alert_webhook_url` | string | — | **yes** |

### Outputs (`outputs.tf`) — drive `quickstart.md` and the wiring contract

| Output | Sensitive | Maps to GitHub |
|--------|-----------|----------------|
| `db_connection_string` | **yes** | (internal — auto-wired into `dev-db-connection`) |
| `wif_provider` | no | secret `GCP_WIF_PROVIDER` |
| `deployer_service_account` | no | secret `GCP_DEPLOY_SERVICE_ACCOUNT` |
| `gcp_region` | no | variable `GCP_REGION` |
| `cloudflare_account_id` | no | secret `CLOUDFLARE_ACCOUNT_ID` |
| `cloudflare_api_token` | **yes** | secret `CLOUDFLARE_API_TOKEN` (echoed input) |
| `deploy_alert_webhook_url` | **yes** | secret `DEPLOY_ALERT_WEBHOOK_URL` (echoed input) |
| `cloud_run_service_url` | no | sanity check / health probe target |
| `image_repository` | no | (internal: the Artifact Registry path `test.yml`/`pr-env.yml` push to; PR #242) |
| `next_steps` | no | human checklist ending with "set `DEV_DEPLOY_ENABLED=true` **last**" |

## Validation / invariants

- `container_image` change is **ignored** after first apply (FR-007).
- `secret_id` = `"${var.secret_prefix}-…"`; with `secret_prefix = "dev"` they equal the literal
  matrix IDs exactly (FR-013/029) — the implement step asserts this.
- `aspnet_environment` for Dev is `"Dev"`; for a future Prod it MUST be `"Production"` (not `"prod"`)
  and Staging `"Staging"`.
- Neon project/branch are created **per environment instantiation**, so the Dev database is distinct
  from any Staging/Prod database (FR-004).
- `db_connection_string` matches `^Host=.*;SSL Mode=Require;Channel Binding=Require$` and contains no
  `postgresql://` (FR-003).
- WIF attribute condition equals `assertion.repository == "nbon12/hoa_management_system"` (FR-012).
- Sensitive variables/outputs never appear in committed files (SC-005).
- Re-`plan` after `apply` ⇒ no changes (SC-003).
