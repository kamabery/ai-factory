# The apply identity: what previews' `terraform apply` and `destroy` sign in as. The Terraform they run is written by
# agents, so what this may do is the guard. What it cannot guard: Contributor reaches everything in the subscription
# (roadmap spec 34, "Accepted risks").

resource "azuread_application" "apply" {
  display_name = "factory-preview-terraform"

  lifecycle {
    ignore_changes = [owners, tags, notes, description, api]
  }
}

resource "azuread_service_principal" "apply" {
  client_id = azuread_application.apply.client_id
}

# Both halves are needed. job_workflow_ref: a job in an agent's branch, even one that edits its copy of the workflow,
# carries another value. sub: ai-factory is public, so anyone's repo can call the workflow. Proven live 2026-12-10.
resource "azuread_application_flexible_federated_identity_credential" "apply" {
  application_id             = azuread_application.apply.id
  display_name               = "locked-workflow"
  issuer                     = "https://token.actions.githubusercontent.com"
  audience                   = "api://AzureADTokenExchange"
  claims_matching_expression = "claims['sub'] matches 'repo:${var.github_owner}@${var.github_owner_id}/*' and claims['job_workflow_ref'] matches '${var.locked_workflow}'"
}

resource "azurerm_role_assignment" "apply_state" {
  scope                = azurerm_storage_container.tfstate["previews"].id
  role_definition_name = "Storage Blob Data Contributor"
  principal_id         = azuread_service_principal.apply.object_id
  principal_type       = "ServicePrincipal"
}

resource "azurerm_role_assignment" "apply_contributor" {
  scope                = local.subscription_scope
  role_definition_name = "Contributor"
  principal_id         = azuread_service_principal.apply.object_id
  principal_type       = "ServicePrincipal"
}

locals {
  # Every role the templates' IaC grants. A template that grants another one fails its apply until it is added here.
  grantable_roles = [
    "7f951dda-4ed3-4680-a7ca-43fe172d538d", # AcrPull
    "4633458b-17de-408a-b874-0445c86b69e6", # Key Vault Secrets User
    "b86a8fe4-44ce-4948-aee5-eccb2c155cd7", # Key Vault Secrets Officer
    "76199698-9eea-4c19-bc75-cec21354c6b6", # Storage Table Data Reader
    "0a9a7e1f-b9d0-4cc4-a60d-0319b160aaa3", # Storage Table Data Contributor
    "b7e6dc6d-f1e8-4753-8033-0f276bb0955b", # Storage Blob Data Owner
    "090c5cfd-751d-490a-894a-3ce6f1109419", # Azure Service Bus Data Owner
    "d5a91429-5739-47e2-a06b-3470a27159e7", # EventGrid Data Sender
  ]
  grantable = "ForAnyOfAnyValues:GuidEquals {${join(", ", local.grantable_roles)}}"
}

# Contributor cannot grant roles, and a preview's Terraform must (a managed identity's registry pull). User Access
# Administrator could grant itself Owner; this can only grant, and remove, the roles above.
resource "azurerm_role_assignment" "apply_grants" {
  scope                = local.subscription_scope
  role_definition_name = "Role Based Access Control Administrator"
  principal_id         = azuread_service_principal.apply.object_id
  principal_type       = "ServicePrincipal"
  condition_version    = "2.0"
  condition = join(" AND ", [
    "((!(ActionMatches{'Microsoft.Authorization/roleAssignments/write'})) OR (@Request[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ${local.grantable}))",
    "((!(ActionMatches{'Microsoft.Authorization/roleAssignments/delete'})) OR (@Resource[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ${local.grantable}))",
  ])
}
