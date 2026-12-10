# The telemetry proof (deploy step 7b and the canary, spec 26) queries each preview's Application Insights through
# az rest. Each preview is a resource group of its own, so Monitoring Reader goes on the subscription: read only,
# and only with deploys on (FACTORY_DEPLOYS in settings).

locals {
  deploys = lower(trimspace(lookup(var.settings, "FACTORY_DEPLOYS", ""))) == "on"
}

resource "azurerm_role_assignment" "telemetry" {
  count              = local.deploys ? 1 : 0
  scope              = "/subscriptions/${var.subscription_id}"
  role_definition_id = "/subscriptions/${var.subscription_id}/providers/Microsoft.Authorization/roleDefinitions/43d0d8ad-25c7-4714-9337-8ba259a9fe05"
  principal_id       = azurerm_user_assigned_identity.factory.principal_id
  principal_type     = "ServicePrincipal"
}
