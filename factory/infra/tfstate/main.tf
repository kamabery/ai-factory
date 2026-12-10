# The state account. No firewall: GitHub's runners have no fixed address. Entra sign-in and the roles below are what
# keep it closed. (The board's state account, factory/infra/state, has a firewall, which is why this is another one.)

data "azurerm_client_config" "current" {}

locals {
  subscription_scope = "/subscriptions/${var.subscription_id}"
  tags               = { purpose = "ai-factory-tfstate" }
}

resource "azurerm_resource_group" "tfstate" {
  name     = var.resource_group_name
  location = var.location
  tags     = local.tags
}

resource "azurerm_storage_account" "tfstate" {
  # From the subscription id rather than random, so the name is known even if this root's own state is lost.
  name                     = "stfactorytf${substr(sha256(var.subscription_id), 0, 8)}"
  resource_group_name      = azurerm_resource_group.tfstate.name
  location                 = azurerm_resource_group.tfstate.location
  account_kind             = "StorageV2"
  account_tier             = "Standard"
  account_replication_type = "LRS"

  shared_access_key_enabled       = false
  default_to_oauth_authentication = true
  min_tls_version                 = "TLS1_2"
  https_traffic_only_enabled      = true
  allow_nested_items_to_be_public = false

  blob_properties {
    versioning_enabled = true

    delete_retention_policy {
      days = 30
    }
    container_delete_retention_policy {
      days = 30
    }
  }

  tags = local.tags
}

# Contributor cannot remove a lock, so agent-written Terraform cannot delete the account.
resource "azurerm_management_lock" "tfstate" {
  name       = "keep-terraform-state"
  scope      = azurerm_storage_account.tfstate.id
  lock_level = "CanNotDelete"
  notes      = "Holds every Terraform state (ai-factory spec 34)."
}

resource "azurerm_storage_container" "tfstate" {
  for_each = toset(["previews", "roots"])

  name                  = each.key
  storage_account_id    = azurerm_storage_account.tfstate.id
  container_access_type = "private"
}

# Whoever applies this. Owner, because only Owner can delete old state versions.
resource "azurerm_role_assignment" "admin_state" {
  scope                = azurerm_storage_account.tfstate.id
  role_definition_name = "Storage Blob Data Owner"
  principal_id         = data.azurerm_client_config.current.object_id
}
