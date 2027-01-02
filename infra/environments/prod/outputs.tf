# The first two go into the GitHub Environment "prod" after the first apply (infra/README.md, "Production").
output "wif_provider" {
  value = module.environment.wif_provider
}

output "deployer_service_account" {
  value = module.environment.deployer_service_account
}

output "cloud_run_service_url" {
  value = module.environment.cloud_run_service_url
}

output "image_repository" {
  value = module.environment.image_repository
}

output "db_backups_bucket" {
  value = google_storage_bucket.db_backups.name
}

output "edge_rule" {
  value     = module.environment.edge_rule
  sensitive = true
}
