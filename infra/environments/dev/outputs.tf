# Re-export the module outputs unchanged so `tofu output` at the environment root drives GH wiring
# (FR-023, SC-006). Sensitivity is preserved from the module.

output "db_connection_string" {
  value     = module.environment.db_connection_string
  sensitive = true
}

output "wif_provider" {
  value = module.environment.wif_provider
}

output "deployer_service_account" {
  value = module.environment.deployer_service_account
}

output "gcp_region" {
  value = module.environment.gcp_region
}

output "cloudflare_account_id" {
  value = module.environment.cloudflare_account_id
}

output "cloudflare_api_token" {
  value     = module.environment.cloudflare_api_token
  sensitive = true
}

output "deploy_alert_webhook_url" {
  value     = module.environment.deploy_alert_webhook_url
  sensitive = true
}

output "cloud_run_service_url" {
  value = module.environment.cloud_run_service_url
}

output "image_repository" {
  value = module.environment.image_repository
}

output "next_steps" {
  value = module.environment.next_steps
}

output "edge_rule" {
  value     = module.environment.edge_rule
  sensitive = true
}
