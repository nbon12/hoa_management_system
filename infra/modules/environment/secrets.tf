# The nine Secret Manager entries the 009 deploy job maps to .NET env keys (matrix rows 8-16).
# Secret IDs are LITERAL per the contract: secret_id = "${var.secret_prefix}-<name>" → with
# secret_prefix="dev" these resolve to the exact dev-* IDs (FR-013/029). dev-db-connection is
# auto-wired from Neon (FR-014); the eight operator secrets take their first version from tfvars and
# then ignore body changes so out-of-band rotation doesn't show as drift (FR-015).

locals {
  # The eight operator-supplied secret names (unprefixed). db-connection is the 9th, auto-wired below.
  operator_secret_names = [
    "jwt-secret",
    "sentry-dsn",
    "stripe-secret-key",
    "stripe-webhook-secret",
    "storage-service-url",
    "storage-access-key",
    "storage-secret-key",
    "scheduler-secret",
  ]

  # 033: secrets the app runs without. Until one is supplied it holds the literal "unset", which the
  # API reads as "not configured", so an environment never waits for an operator.
  optional_secret_names = ["anthropic-api-key"]

  # 046 FR-015: Amazon SES keys, only where email is set up. An "unset" key would fail on each send.
  email_secret_names = local.email_enabled ? ["ses-access-key-id", "ses-secret-access-key"] : []

  all_secret_names = concat(["db-connection"], local.operator_secret_names, local.optional_secret_names, ["edge-secret"], local.email_secret_names)
}

resource "google_secret_manager_secret" "this" {
  for_each = toset(local.all_secret_names)

  project   = var.gcp_project_id
  secret_id = "${var.secret_prefix}-${each.value}"

  replication {
    auto {}
  }
}

# dev-db-connection: payload is the Neon pooled .NET keyword string (local from neon.tf).
resource "google_secret_manager_secret_version" "db_connection" {
  secret      = google_secret_manager_secret.this["db-connection"].id
  secret_data = local.db_connection_string
}

# The eight operator secrets: first version from tfvars, body ignored thereafter (operator rotation).
# for_each is keyed off the NON-sensitive name list (a sensitive value cannot drive for_each); the
# sensitive payload is looked up by key in the body, which is allowed.
resource "google_secret_manager_secret_version" "operator" {
  for_each = toset(local.operator_secret_names)

  secret      = google_secret_manager_secret.this[each.key].id
  secret_data = var.operator_secrets[each.key]

  lifecycle {
    ignore_changes = [secret_data]
  }
}

# Optional secrets: the tfvars value if there is one, else "unset". Body ignored thereafter, so an
# operator sets or rotates one with `gcloud secrets versions add` (specs/033-document-knowledge/quickstart.md).
resource "google_secret_manager_secret_version" "optional" {
  for_each = toset(local.optional_secret_names)

  secret      = google_secret_manager_secret.this[each.key].id
  secret_data = lookup(var.operator_secrets, each.key, "unset")

  lifecycle {
    ignore_changes = [secret_data]
  }
}

resource "google_secret_manager_secret_version" "email" {
  for_each = toset(local.email_secret_names)

  secret      = google_secret_manager_secret.this[each.key].id
  secret_data = lookup(var.operator_secrets, each.key, "")

  lifecycle {
    ignore_changes = [secret_data]

    precondition {
      condition     = lookup(var.operator_secrets, each.key, "") != ""
      error_message = "ses_from_email is set, so operator_secrets needs ses-access-key-id and ses-secret-access-key."
    }
  }
}

# 014 FR-002: proves to the API that a request came through Cloudflare, which adds it to each request
# (scripts/edge-rule.sh). Nobody has to supply it: it is made up once, and ignore_changes keeps that value. To
# rotate it, see infra/README.md: a version added by hand would reach the API and not Cloudflare.
resource "google_secret_manager_secret_version" "edge" {
  secret      = google_secret_manager_secret.this["edge-secret"].id
  secret_data = "${uuid()}-${uuid()}"

  lifecycle {
    ignore_changes = [secret_data]

    # On rotation, an instance that starts in between still finds a version.
    create_before_destroy = true
  }
}

# Runtime SA may access each secret (least privilege — per-secret, not project-wide) (FR-009).
resource "google_secret_manager_secret_iam_member" "runtime_accessor" {
  for_each = google_secret_manager_secret.this

  project   = var.gcp_project_id
  secret_id = each.value.secret_id
  role      = "roles/secretmanager.secretAccessor"
  member    = "serviceAccount:${google_service_account.runtime.email}"
}
