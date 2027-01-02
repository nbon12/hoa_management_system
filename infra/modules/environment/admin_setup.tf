# 046 FR-013: spec 030's setup step as a job with the API's own settings. The promotion gives it the live image
# and runs it with the first Company Administrator's email. Once there is an administrator it changes nothing.
resource "google_cloud_run_v2_job" "admin_setup" {
  count = var.enable_admin_setup_job ? 1 : 0

  project  = var.gcp_project_id
  name     = "nekohoa-admin-setup-${var.env_name}"
  location = var.gcp_region

  template {
    template {
      service_account = google_service_account.runtime.email
      max_retries     = 0
      timeout         = "600s"

      containers {
        image = var.container_image
        # Without arguments the image would start the API. This only says that the email is missing.
        args = ["--grant-company-admin"]

        resources {
          limits = {
            cpu    = "1"
            memory = "1Gi"
          }
        }

        dynamic "env" {
          for_each = local.plain_env
          content {
            name  = env.value.name
            value = env.value.value
          }
        }

        dynamic "env" {
          for_each = local.secret_env
          content {
            name = env.key
            value_source {
              secret_key_ref {
                secret  = google_secret_manager_secret.this[env.value].secret_id
                version = "latest"
              }
            }
          }
        }
      }
    }
  }

  # The promotion owns the image, as with the service.
  lifecycle {
    ignore_changes = [template[0].template[0].containers[0].image, client, client_version]
  }

  depends_on = [
    google_secret_manager_secret_version.db_connection,
    google_secret_manager_secret_version.operator,
    google_secret_manager_secret_version.optional,
    google_secret_manager_secret_version.edge,
    google_secret_manager_secret_version.email,
    google_secret_manager_secret_iam_member.runtime_accessor,
  ]
}
