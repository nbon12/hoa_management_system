# Production (spec 046): the same module as Dev, with inputs of its own. Nothing applies this on a merge. The
# scheduled promotion does, and only while the repository variable PROD_OPS_AUTOMATED is "on".

provider "google" {
  project = var.gcp_project_id
  region  = var.gcp_region
}

provider "google-beta" {
  project = var.gcp_project_id
  region  = var.gcp_region
}

provider "cloudflare" {
  api_token = var.cloudflare_api_token
}

provider "neon" {
  api_key = var.neon_api_key
}

module "environment" {
  source = "../../modules/environment"

  env_name           = "prod"
  aspnet_environment = "Production"
  secret_prefix      = "prod"
  state_bucket       = "${var.gcp_project_id}-tfstate" # the bucket that init gets; see backend.tf

  gcp_project_id    = var.gcp_project_id
  gcp_region        = var.gcp_region
  github_repository = var.github_repository

  # Only a job on main in the GitHub Environment "prod" can sign in here (FR-002).
  wif_github_environment = "prod"

  # The same addresses are in HOAManagementCompany/appsettings.Production.json and
  # neko-hoa/src/environments/environment.ts. ProductionStartTests compares them.
  frontend_domain   = "nekohoa.com"
  api_domain        = "api.nekohoa.com"
  enable_api_domain = var.enable_api_domain
  api_dns_proxied   = var.api_dns_proxied

  stripe_publishable_key = var.stripe_publishable_key

  ses_region     = var.ses_region
  ses_from_email = var.ses_from_email

  enable_admin_setup_job = true

  neon_region_id                 = var.neon_region_id
  neon_api_key                   = var.neon_api_key
  neon_pg_version                = 17 # what the tests and the backup tools use
  neon_history_retention_seconds = var.neon_history_retention_seconds

  cloudflare_api_token  = var.cloudflare_api_token
  cloudflare_account_id = var.cloudflare_account_id
  cloudflare_zone_id    = var.cloudflare_zone_id

  operator_secrets         = var.operator_secrets
  deploy_alert_webhook_url = "" # the promotion reports on the ops log
}

# Daily database backups (FR-017). They are in Google Cloud, so losing the Neon project doesn't lose them.
resource "google_storage_bucket" "db_backups" {
  project  = var.gcp_project_id
  name     = "${var.gcp_project_id}-db-backups"
  location = var.gcp_region

  uniform_bucket_level_access = true
  public_access_prevention    = "enforced"

  # Nobody can delete or replace a backup in its first 7 days. Locked, because this repository's own identity owns
  # the project and could otherwise remove the rule first. The lock can't be undone, and the 7 days can only grow.
  retention_policy {
    is_locked        = true
    retention_period = 604800
  }

  lifecycle_rule {
    action {
      type = "Delete"
    }
    condition {
      age = 35 # days
    }
  }
}
