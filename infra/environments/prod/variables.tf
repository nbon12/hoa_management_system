# Production inputs. The promotion passes them as TF_VAR_* from the GitHub Environment "prod". For the first
# apply they come from a gitignored terraform.tfvars; terraform.tfvars.example documents the shape.

variable "gcp_project_id" {
  type = string
}

variable "gcp_region" {
  type    = string
  default = "us-central1"
}

variable "github_repository" {
  type    = string
  default = "nbon12/hoa_management_system"
}

variable "enable_api_domain" {
  description = "Create the api.nekohoa.com custom-domain mapping + record (needs Google domain verification first)."
  type        = bool
  default     = true
}

variable "api_dns_proxied" {
  description = "Proxied Full(strict) for the API custom domain. Default true now that the managed cert is issued; CI keeps it proxied. (Set false only to re-issue/replace the cert via grey-cloud.)"
  type        = bool
  default     = true
}

variable "stripe_publishable_key" {
  description = "Stripe publishable key (pk_live_…, or pk_test_… to try Production without real money). Non-secret; set as a Cloud Run env var."
  type        = string
}

variable "neon_region_id" {
  type    = string
  default = "aws-us-east-1"
}

variable "neon_history_retention_seconds" {
  description = "How far back Neon can restore. 21600 (6 hours) works on every plan; 604800 is 7 days."
  type        = number
  default     = 21600
}

variable "neon_api_key" {
  type      = string
  sensitive = true
}

variable "cloudflare_api_token" {
  type      = string
  sensitive = true
}

variable "cloudflare_account_id" {
  type = string
}

variable "cloudflare_zone_id" {
  type = string
}

variable "operator_secrets" {
  description = "The eight operator secret values (see the module), and with ses_from_email also ses-access-key-id and ses-secret-access-key."
  type        = map(string)
  sensitive   = true
}

variable "deploy_alert_webhook_url" {
  type      = string
  sensitive = true
}

variable "ses_region" {
  type    = string
  default = "us-east-1"
}

variable "ses_from_email" {
  description = "Sender address of Production's email. Empty: Production sends none, and the first Company Administrator can't be invited."
  type        = string
  default     = ""
}
