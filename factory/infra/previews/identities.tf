# The subscription's tenant: the identity GitHub Actions builds and publishes as. It uses OIDC, so there is no secret to
# store or rotate. Each preview's resource group does not exist until the job deploys, so the grant is on the whole
# subscription (docs/DEPLOY.md, "What it creates, and why").

locals {
  subscription_scope = "/subscriptions/${var.subscription_id}"
}

# GitHub Actions builds images into a preview's registry and runs its schema step. `factory deploy` adds one federated
# credential per target repo (repo:<owner>/<name>:environment:preview) under your az login; they are not managed here.
resource "azuread_application" "github" {
  display_name = "factory-github-actions"

  lifecycle {
    # The per-target federated credentials, and what az or the portal set (an api block, owners), stay as they are.
    ignore_changes = [owners, tags, notes, description, api]
  }
}

resource "azuread_service_principal" "github" {
  client_id = azuread_application.github.client_id
}

resource "azurerm_role_assignment" "github_contributor" {
  scope                = local.subscription_scope
  role_definition_name = "Contributor"
  principal_id         = azuread_service_principal.github.object_id
  principal_type       = "ServicePrincipal"
}

# The identity that runs previews' Terraform, and its roles on the subscription: factory/infra/tfstate.
data "azuread_service_principal" "apply" {
  display_name = "factory-preview-terraform"
}
