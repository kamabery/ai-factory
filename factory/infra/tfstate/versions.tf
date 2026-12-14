# Where Terraform state lives since the factory left HCP Terraform (roadmap spec 34), and the identity GitHub Actions
# runs previews' Terraform as. Applied by hand, never by `factory`, under your `az login` (a work account such as
# factory-admin). The contract's "Deploy" section says what each part is for.
#
# Its own state is in the account it makes, container `roots`. The first apply has nowhere to put it, so it runs with
# local state (backend_override.tf, gitignored) and is then moved with `terraform init -migrate-state`.

terraform {
  required_version = ">= 1.9.0"

  # The account's name is passed at init: -backend-config="storage_account_name=<output storage_account>".
  backend "azurerm" {
    container_name   = "roots"
    key              = "tfstate.tfstate"
    use_azuread_auth = true
  }

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 4.17"
    }
    azuread = {
      source  = "hashicorp/azuread"
      version = "~> 3.10"
    }
  }
}

provider "azurerm" {
  features {}
  subscription_id     = var.subscription_id
  storage_use_azuread = true
}

provider "azuread" {
  tenant_id = var.tenant_id
}
