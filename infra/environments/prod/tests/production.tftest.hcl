# 046: what Production is, checked on every pull request with mocked providers: no account and no live call.
# Run: tofu init -backend=false && tofu test

mock_provider "google" {
  # The provider checks the form of this name where it is used.
  mock_resource "google_service_account" {
    defaults = {
      name = "projects/test-project/serviceAccounts/nekohoa-test@test-project.iam.gserviceaccount.com"
    }
  }
}
mock_provider "google-beta" {}
mock_provider "cloudflare" {}
mock_provider "neon" {}

variables {
  gcp_project_id           = "test-project"
  stripe_publishable_key   = "pk_test_placeholder"
  neon_api_key             = "placeholder"
  cloudflare_api_token     = "placeholder"
  cloudflare_account_id    = "0123456789abcdef0123456789abcdef"
  cloudflare_zone_id       = "0123456789abcdef0123456789abcdef"
  deploy_alert_webhook_url = "https://placeholder.invalid"
  ses_from_email           = "no-reply@example.com"
  operator_secrets = {
    "jwt-secret"            = "placeholder"
    "sentry-dsn"            = "placeholder"
    "stripe-secret-key"     = "placeholder"
    "stripe-webhook-secret" = "placeholder"
    "storage-service-url"   = "placeholder"
    "storage-access-key"    = "placeholder"
    "storage-secret-key"    = "placeholder"
    "scheduler-secret"      = "placeholder"
    "ses-access-key-id"     = "placeholder"
    "ses-secret-access-key" = "placeholder"
  }
}

# US1-AS4
run "only_main_in_the_prod_environment_can_sign_in" {
  command = apply

  assert {
    condition     = module.environment.wif_condition == "assertion.repository == \"nbon12/hoa_management_system\" && assertion.environment == \"prod\" && assertion.ref == \"refs/heads/main\""
    error_message = "Production must accept only a job on main in the GitHub Environment prod."
  }
}

# US3, FR-012 and FR-015
run "the_api_is_production_and_can_send_email" {
  command = apply

  assert {
    condition     = module.environment.api_env["ASPNETCORE_ENVIRONMENT"] == "Production"
    error_message = "The API must run as Production."
  }

  assert {
    condition     = module.environment.api_env["ArchitecturalReview__AppBaseUrl"] == "https://nekohoa.com" && module.environment.api_env["AiConnections__PublicBaseUrl"] == "https://api.nekohoa.com"
    error_message = "The addresses must be Production's."
  }

  assert {
    condition     = module.environment.api_env["Ses__FromEmail"] == "no-reply@example.com" && module.environment.api_env["Ses__SecretAccessKey"] == "secret:prod-ses-secret-access-key"
    error_message = "The API must get the email settings."
  }

  assert {
    condition     = alltrue([for v in values(module.environment.api_env) : startswith(v, "secret:prod-") if startswith(v, "secret:")])
    error_message = "Production may use only its own secrets."
  }

  # US3-AS3: the setup step talks to the same database and sends the same email as the API.
  assert {
    condition     = module.environment.admin_setup_env == module.environment.api_env
    error_message = "The setup job must have the API's settings."
  }
}

run "without_a_sender_there_is_no_email_and_no_ses_secret" {
  command = apply

  variables {
    ses_from_email = ""
  }

  assert {
    condition     = length([for name in keys(module.environment.api_env) : name if startswith(name, "Ses__")]) == 0
    error_message = "Half-configured email stops the API from starting."
  }
}

# US4-AS5
run "backups_are_private_and_kept" {
  command = plan

  assert {
    condition     = google_storage_bucket.db_backups.public_access_prevention == "enforced" && google_storage_bucket.db_backups.uniform_bucket_level_access
    error_message = "Backups must not be public."
  }

  assert {
    condition     = google_storage_bucket.db_backups.retention_policy[0].retention_period == 7 * 24 * 3600 && google_storage_bucket.db_backups.retention_policy[0].is_locked
    error_message = "A backup must not be deletable for 7 days, and nobody may remove that rule."
  }

  assert {
    condition     = one(google_storage_bucket.db_backups.lifecycle_rule[0].condition).age == 35 && one(google_storage_bucket.db_backups.lifecycle_rule[0].action).type == "Delete"
    error_message = "Backups must be kept for 35 days."
  }
}
