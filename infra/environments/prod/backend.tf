terraform {
  required_version = ">= 1.8.0"

  # Production's state is in a bucket in Production's own project, so Dev's identity can't read it. The bucket
  # name is passed at init: tofu init -backend-config="bucket=<project>-tfstate".
  backend "gcs" {
    prefix = "state/prod"
  }

  # Root must declare the providers it configures; pins mirror modules/environment/versions.tf.
  required_providers {
    google = {
      source  = "hashicorp/google"
      version = "~> 5.0"
    }
    google-beta = {
      source  = "hashicorp/google-beta"
      version = "~> 5.0"
    }
    cloudflare = {
      source  = "cloudflare/cloudflare"
      version = "~> 4.0"
    }
    # COMMUNITY-MAINTAINED — see modules/environment/versions.tf (FR-021).
    neon = {
      source  = "kislerdm/neon"
      version = "= 0.6.3"
    }
  }
}
