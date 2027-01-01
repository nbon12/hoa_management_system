# 027-board-arc-review (research R6): hourly Cloud Scheduler job that calls the architectural review
# sweep — pre-deadline board reminders, per-community lapse rules and outbox dispatch. Cloud Run scales
# to zero, so an in-process timer would never fire; the endpoint is idempotent, so an extra or retried
# run is harmless. Authenticated by the shared X-Scheduler-Secret header (same secret the API reads as
# Jobs__SchedulerSharedSecret). The header takes the tfvars value of scheduler-secret: rotate it through
# tfvars (not out-of-band) so the job and the API stay in step. PR environments get no job; run the
# sweep there by hand (see specs/027-board-arc-review/quickstart.md).

resource "google_cloud_scheduler_job" "arc_sweep" {
  project          = var.gcp_project_id
  region           = var.gcp_region
  name             = "nekohoa-arc-sweep-${var.env_name}"
  description      = "Hourly architectural review sweep (reminders, lapse rules, email dispatch)."
  schedule         = "7 * * * *"
  time_zone        = "Etc/UTC"
  attempt_deadline = "180s"

  retry_config {
    retry_count = 1
  }

  http_target {
    http_method = "POST"
    uri         = "${google_cloud_run_v2_service.api.uri}/api/v1/architectural/jobs/sweep"

    headers = {
      "X-Scheduler-Secret" = google_secret_manager_secret_version.operator["scheduler-secret"].secret_data
    }
  }
}

# 033-document-knowledge: hourly job that continues document conversions nobody is watching (the open
# Documents page drives its own). The endpoint stops after two minutes and leaves the rest for the next
# run; every step is leased and resumable, so an extra or retried run is harmless.
resource "google_cloud_scheduler_job" "document_conversion" {
  project          = var.gcp_project_id
  region           = var.gcp_region
  name             = "nekohoa-document-conversion-${var.env_name}"
  description      = "Hourly continuation of waiting document conversions."
  schedule         = "37 * * * *"
  time_zone        = "Etc/UTC"
  attempt_deadline = "300s"

  retry_config {
    retry_count = 0
  }

  http_target {
    http_method = "POST"
    uri         = "${google_cloud_run_v2_service.api.uri}/api/v1/documents/jobs/convert"

    headers = {
      "X-Scheduler-Secret" = google_secret_manager_secret_version.operator["scheduler-secret"].secret_data
    }
  }
}

# 040-community-publishing (FR-010): emails residents about announcements and events that were scheduled, and
# sends what is left of those published while the editor closed the app. Scheduled posts appear in the app
# without it. Most are scheduled on the hour or half hour, so it runs a minute after each. Running every few minutes
# would keep the database awake all day. Each email is sent once however often this runs.
resource "google_cloud_scheduler_job" "community_send_posts" {
  project          = var.gcp_project_id
  region           = var.gcp_region
  name             = "nekohoa-community-send-posts-${var.env_name}"
  description      = "Twice-hourly emails about scheduled announcements and events."
  schedule         = "1,31 * * * *"
  time_zone        = "Etc/UTC"
  attempt_deadline = "180s"

  retry_config {
    retry_count = 1
  }

  http_target {
    http_method = "POST"
    uri         = "${google_cloud_run_v2_service.api.uri}/api/v1/community/jobs/send-posts"

    headers = {
      "X-Scheduler-Secret" = google_secret_manager_secret_version.operator["scheduler-secret"].secret_data
    }
  }
}

# 039-assessments-and-charges (FR-004): charges each home its monthly dues on its due day, by the community's
# date. 11:11 UTC is after midnight and the same date in every US time zone, and before the day's first
# auto-pay run (14:41), so a draft of the full balance includes dues charged that day. The later runs are for
# homes an earlier one missed. Each home is charged once a month however often this runs.
resource "google_cloud_scheduler_job" "payments_post_dues" {
  project          = var.gcp_project_id
  region           = var.gcp_region
  name             = "nekohoa-payments-post-dues-${var.env_name}"
  description      = "Monthly dues, charged on each home's due day."
  schedule         = "11 11,13,21 * * *"
  time_zone        = "Etc/UTC"
  attempt_deadline = "300s"

  retry_config {
    retry_count          = 3
    min_backoff_duration = "300s"
    max_backoff_duration = "1800s"
  }

  http_target {
    http_method = "POST"
    uri         = "${google_cloud_run_v2_service.api.uri}/api/v1/payments/jobs/post-dues"

    headers = {
      "X-Scheduler-Secret" = google_secret_manager_secret_version.operator["scheduler-secret"].secret_data
    }
  }
}

# 006-stripe-payments (FR-010, FR-011c): the auto-pay run. It charges the schedules whose draft day is
# today in UTC, first at mid-morning US time, when the UTC and US dates agree, and again in the
# US evening, for residents who enrolled on their draft day after the first run. Each schedule is
# charged once per month however often this runs, so the second run and a retry are safe. It
# starts at 22:41 so that even slow retries finish before midnight UTC, when "today" changes. Keep
# RecurringDraftService.LastRunUtc equal to it. The endpoint answers 503 when a
# schedule couldn't be attempted (Stripe unreachable), and the retries pick up only those.
resource "google_cloud_scheduler_job" "payments_run_drafts" {
  project          = var.gcp_project_id
  region           = var.gcp_region
  name             = "nekohoa-payments-run-drafts-${var.env_name}"
  description      = "Twice-daily auto-pay drafts and variable-amount notices."
  schedule         = "41 14,22 * * *"
  time_zone        = "Etc/UTC"
  attempt_deadline = "300s"

  retry_config {
    retry_count          = 3
    min_backoff_duration = "300s"
    max_backoff_duration = "1800s"
  }

  http_target {
    http_method = "POST"
    uri         = "${google_cloud_run_v2_service.api.uri}/api/v1/payments/jobs/run-drafts"

    headers = {
      "X-Scheduler-Secret" = google_secret_manager_secret_version.operator["scheduler-secret"].secret_data
    }
  }
}

# 006-stripe-payments (FR-033, FR-034): the hourly backstop for missed webhooks, bank payments that never
# reported back, and queued emails and texts that weren't sent.
resource "google_cloud_scheduler_job" "payments_reconcile" {
  project          = var.gcp_project_id
  region           = var.gcp_region
  name             = "nekohoa-payments-reconcile-${var.env_name}"
  description      = "Hourly payment reconciliation, webhook retries and email dispatch."
  schedule         = "52 * * * *"
  time_zone        = "Etc/UTC"
  attempt_deadline = "300s"

  retry_config {
    retry_count = 1
  }

  http_target {
    http_method = "POST"
    uri         = "${google_cloud_run_v2_service.api.uri}/api/v1/payments/jobs/reconcile"

    headers = {
      "X-Scheduler-Secret" = google_secret_manager_secret_version.operator["scheduler-secret"].secret_data
    }
  }
}
