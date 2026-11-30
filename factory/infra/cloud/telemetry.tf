# The telemetry proof (deploy step 7b and the canary, spec 26) queries each preview's Application Insights through
# az rest. Previews are resource groups HCP makes per job, so Monitoring Reader goes on the subscription: read only,
# and only with previews (HCP_ORG in settings).

resource "azurerm_role_assignment" "telemetry" {
  count              = lookup(var.settings, "HCP_ORG", null) == null ? 0 : 1
  scope              = "/subscriptions/${var.subscription_id}"
  role_definition_id = "/subscriptions/${var.subscription_id}/providers/Microsoft.Authorization/roleDefinitions/43d0d8ad-25c7-4714-9337-8ba259a9fe05"
  principal_id       = azurerm_user_assigned_identity.factory.principal_id
  principal_type     = "ServicePrincipal"
}
