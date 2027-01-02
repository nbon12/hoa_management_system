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

  variables {
    enable_edge_auth_rule = true
  }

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

  assert {
    condition = one(flatten([
      for r in cloudflare_ruleset.edge_auth[0].rules : [
        for p in r.action_parameters : [
          for h in p.headers : h.name == "X-Edge-Auth" && h.operation == "set"
          && nonsensitive(h.value == google_secret_manager_secret_version.edge.secret_data)
        ]
      ]
    ]))
    error_message = "Cloudflare doesn't send the secret that the API expects."
  }

  assert {
    condition     = one([for r in cloudflare_ruleset.edge_auth[0].rules : r.expression]) == "(http.host eq \"api-test.example.com\")"
    error_message = "The secret must go to this environment's API and nowhere else."
  }

  assert {
    condition     = nonsensitive(length(google_secret_manager_secret_version.edge.secret_data)) == 73
    error_message = "The edge secret must be two random UUIDs."
  }
}

run "without_the_permission_there_is_no_rule" {
  command = plan

  assert {
    condition     = length(cloudflare_ruleset.edge_auth) == 0
    error_message = "The rule needs a token permission, so it must be off by default."
  }
}
