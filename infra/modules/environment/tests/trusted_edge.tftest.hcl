# 014 FR-002: Cloudflare and the API share one secret, so that the API can trust CF-Connecting-IP. What the
# API does with it is tested in HOAManagementCompany.Tests/Integration/RateLimiting/.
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
  env_name               = "test"
  aspnet_environment     = "Dev"
  secret_prefix          = "test"
  state_bucket           = "test-tfstate"
  gcp_project_id         = "test-project"
  gcp_region             = "us-central1"
  github_repository      = "example/example"
  frontend_domain        = "test.example.com"
  api_domain             = "api-test.example.com"
  enable_api_domain      = true
  api_dns_proxied        = true
  container_image        = "us-docker.pkg.dev/cloudrun/container/hello"
  stripe_publishable_key = "pk_test_placeholder"
  neon_region_id         = "aws-us-east-1"
  neon_api_key           = "placeholder"
  cloudflare_api_token   = "placeholder"
  cloudflare_account_id  = "0123456789abcdef0123456789abcdef"
  cloudflare_zone_id     = "0123456789abcdef0123456789abcdef"
  operator_secrets = {
    "jwt-secret"            = "placeholder"
    "sentry-dsn"            = "placeholder"
    "stripe-secret-key"     = "placeholder"
    "stripe-webhook-secret" = "placeholder"
    "storage-service-url"   = "placeholder"
    "storage-access-key"    = "placeholder"
    "storage-secret-key"    = "placeholder"
    "scheduler-secret"      = "placeholder"
  }
  deploy_alert_webhook_url = "https://placeholder.invalid"
}

run "cloudflare_sends_the_secret_the_api_expects" {
  command = apply

  assert {
    condition = one([
      for e in google_cloud_run_v2_service.api.template[0].containers[0].env : e.value
      if e.name == "RateLimiting__TrustedEdge__SecretHeaderName"
    ]) == "X-Edge-Auth"
    error_message = "The API isn't told which header carries the edge secret."
  }

  assert {
    condition = one([
      for e in google_cloud_run_v2_service.api.template[0].containers[0].env : e.value_source[0].secret_key_ref[0].secret
      if e.name == "RateLimiting__TrustedEdge__SecretHeaderValue"
    ]) == "test-edge-secret"
    error_message = "The API doesn't get the edge secret from Secret Manager."
  }

  # What scripts/edge-rule.sh turns into the rule. Its own tests cover the rest.
  assert {
    condition = nonsensitive(output.edge_rule == {
      env    = "test"
      host   = "api-test.example.com"
      header = "X-Edge-Auth"
      secret = google_secret_manager_secret_version.edge.secret_data
    })
    error_message = "Cloudflare wouldn't send the secret that the API expects."
  }

  assert {
    condition     = nonsensitive(length(google_secret_manager_secret_version.edge.secret_data)) == 73
    error_message = "The edge secret must be two random UUIDs."
  }
}

run "without_a_domain_there_is_no_host_for_the_rule" {
  command = apply

  variables {
    enable_api_domain = false
  }

  assert {
    condition     = nonsensitive(output.edge_rule.host) == ""
    error_message = "Requests to *.run.app don't pass Cloudflare, so there must be no rule."
  }
}

# 046 FR-002 and FR-015 are Production's. An environment that doesn't ask for them stays as it was.
run "the_defaults_are_devs" {
  command = apply

  assert {
    condition     = output.wif_condition == "assertion.repository == \"example/example\""
    error_message = "Dev's sign-in also serves pull requests."
  }

  assert {
    condition     = output.admin_setup_env == null && length([for name in keys(output.api_env) : name if startswith(name, "Ses__")]) == 0
    error_message = "No setup job and no email by default."
  }
}

run "a_sender_without_keys_is_refused" {
  command = plan

  variables {
    ses_from_email = "no-reply@example.com"
  }

  expect_failures = [google_secret_manager_secret_version.email]
}
