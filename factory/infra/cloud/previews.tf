# The deployed factory reads each preview's outputs (its urls, its QA user) from that preview's Terraform state (spec 34).
# The previews container only: the same account's roots container holds the factory's own state.

resource "azurerm_role_assignment" "preview_state" {
  count              = local.deploys ? 1 : 0
  scope              = "/subscriptions/${var.subscription_id}/resourceGroups/${var.tfstate_resource_group}/providers/Microsoft.Storage/storageAccounts/${var.settings["TF_STATE_ACCOUNT"]}/blobServices/default/containers/previews"
  role_definition_id = "/subscriptions/${var.subscription_id}/providers/Microsoft.Authorization/roleDefinitions/2a2b9908-6ea1-4ae2-8e65-a410df84e7d1"
  principal_id       = azurerm_user_assigned_identity.factory.principal_id
  principal_type     = "ServicePrincipal"
}
