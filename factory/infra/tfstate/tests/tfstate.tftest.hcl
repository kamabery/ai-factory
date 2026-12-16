# Offline: every provider is mocked, so this needs no Azure (terraform init -backend=false; terraform test). It pins
# what keeps agent-written Terraform in bounds: who Azure trusts as the apply identity, what that identity may grant,
# and which state it may open.

mock_provider "azurerm" {
  mock_resource "azurerm_resource_group" {
    defaults = { id = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-factory-tfstate" }
  }
  mock_resource "azurerm_storage_account" {
    defaults = { id = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-factory-tfstate/providers/Microsoft.Storage/storageAccounts/stfactorytftest" }
  }
  mock_data "azurerm_client_config" {
    defaults = { object_id = "99999999-9999-9999-9999-999999999999" }
  }
}

mock_provider "azuread" {
  mock_resource "azuread_application" {
    defaults = { id = "/applications/11111111-1111-1111-1111-111111111111", client_id = "22222222-2222-2222-2222-222222222222" }
  }
  mock_resource "azuread_service_principal" {
    defaults = { object_id = "33333333-3333-3333-3333-333333333333" }
  }
}

# An id each, so that a role on the wrong container fails.
override_resource {
  target = azurerm_storage_container.tfstate["previews"]
  values = { id = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-factory-tfstate/providers/Microsoft.Storage/storageAccounts/stfactorytftest/blobServices/default/containers/previews" }
}

override_resource {
  target = azurerm_storage_container.tfstate["roots"]
  values = { id = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-factory-tfstate/providers/Microsoft.Storage/storageAccounts/stfactorytftest/blobServices/default/containers/roots" }
}

# Every variable: terraform test also loads *.auto.tfvars, and a machine's own setup must not reach the mocks.
variables {
  subscription_id     = "00000000-0000-0000-0000-000000000000"
  tenant_id           = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"
  github_owner        = "someone"
  github_owner_id     = 42
  locked_workflow     = "someone/ai-factory/.github/workflows/preview-terraform.yml@refs/heads/main"
  location            = "eastus2"
  resource_group_name = "rg-factory-tfstate"
}

run "the_state_account" {
  command = apply

  assert {
    condition     = azurerm_storage_account.tfstate.shared_access_key_enabled == false && azurerm_storage_account.tfstate.allow_nested_items_to_be_public == false && azurerm_storage_account.tfstate.min_tls_version == "TLS1_2"
    error_message = "state holds secrets: Entra sign-in only, nothing public"
  }
  assert {
    condition     = azurerm_storage_account.tfstate.blob_properties[0].versioning_enabled && azurerm_storage_account.tfstate.blob_properties[0].delete_retention_policy[0].days == 30 && azurerm_storage_account.tfstate.blob_properties[0].container_delete_retention_policy[0].days == 30
    error_message = "a lost or bad state write must be recoverable: versioning, and 30 days of soft delete on blobs and containers"
  }
  assert {
    condition     = length(azurerm_storage_account.tfstate.network_rules) == 0
    error_message = "GitHub's runners have no fixed address, so a firewall here would keep them out"
  }
  assert {
    condition     = can(regex("^stfactorytf[0-9a-f]{8}$", azurerm_storage_account.tfstate.name))
    error_message = "the account's name comes from the subscription id, so it is known without this root's state"
  }
  assert {
    condition     = azurerm_management_lock.tfstate.lock_level == "CanNotDelete" && azurerm_management_lock.tfstate.scope == azurerm_storage_account.tfstate.id
    error_message = "Contributor cannot remove a lock, so agent-written Terraform cannot delete every state file"
  }
  assert {
    condition     = toset([for c in azurerm_storage_container.tfstate : c.name]) == toset(["previews", "roots"]) && alltrue([for c in azurerm_storage_container.tfstate : c.container_access_type == "private"])
    error_message = "previews' state and the roots' state are separate private containers (spec 34, L3)"
  }
}

run "who_opens_state" {
  command = apply

  assert {
    condition     = azurerm_role_assignment.apply_state.scope == azurerm_storage_container.tfstate["previews"].id && azurerm_role_assignment.apply_state.role_definition_name == "Storage Blob Data Contributor" && azurerm_role_assignment.apply_state.principal_id == "33333333-3333-3333-3333-333333333333"
    error_message = "the apply identity opens previews' state, and only that container"
  }
  assert {
    condition     = azurerm_role_assignment.admin_state.scope == azurerm_storage_account.tfstate.id && azurerm_role_assignment.admin_state.role_definition_name == "Storage Blob Data Owner" && azurerm_role_assignment.admin_state.principal_id == "99999999-9999-9999-9999-999999999999"
    error_message = "whoever applies this opens both containers"
  }
}

run "who_azure_trusts" {
  command = apply

  assert {
    condition     = azuread_application_flexible_federated_identity_credential.apply.claims_matching_expression == "claims['sub'] matches 'repo:someone@42/*' and claims['job_workflow_ref'] matches 'someone/ai-factory/.github/workflows/preview-terraform.yml@refs/heads/main'"
    error_message = "both halves are needed: the workflow (an agent's branch must not sign in) and the owner (ai-factory is public, so anyone can call it)"
  }
  assert {
    condition     = azuread_application_flexible_federated_identity_credential.apply.issuer == "https://token.actions.githubusercontent.com" && azuread_application_flexible_federated_identity_credential.apply.audience == "api://AzureADTokenExchange"
    error_message = "GitHub's tokens, for the Azure token exchange"
  }
}

run "a_workflow_that_is_not_pinned_to_main_is_refused" {
  command         = plan
  expect_failures = [var.locked_workflow]

  variables {
    locked_workflow = "someone/ai-factory/.github/workflows/preview-terraform.yml@*"
  }
}

run "what_the_apply_identity_may_do" {
  command = apply

  assert {
    condition     = azurerm_role_assignment.apply_contributor.role_definition_name == "Contributor" && azurerm_role_assignment.apply_contributor.scope == "/subscriptions/00000000-0000-0000-0000-000000000000"
    error_message = "Contributor on the subscription: a preview's resource group does not exist until it deploys"
  }
  assert {
    condition     = azurerm_role_assignment.apply_grants.role_definition_name == "Role Based Access Control Administrator" && azurerm_role_assignment.apply_grants.condition_version == "2.0"
    error_message = "it grants roles only under a condition, never as User Access Administrator"
  }
  assert {
    condition = azurerm_role_assignment.apply_grants.condition == join(" AND ", [
      "((!(ActionMatches{'Microsoft.Authorization/roleAssignments/write'})) OR (@Request[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ForAnyOfAnyValues:GuidEquals {7f951dda-4ed3-4680-a7ca-43fe172d538d, 4633458b-17de-408a-b874-0445c86b69e6, b86a8fe4-44ce-4948-aee5-eccb2c155cd7, 76199698-9eea-4c19-bc75-cec21354c6b6, 0a9a7e1f-b9d0-4cc4-a60d-0319b160aaa3, b7e6dc6d-f1e8-4753-8033-0f276bb0955b, 090c5cfd-751d-490a-894a-3ce6f1109419, d5a91429-5739-47e2-a06b-3470a27159e7}))",
      "((!(ActionMatches{'Microsoft.Authorization/roleAssignments/delete'})) OR (@Resource[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ForAnyOfAnyValues:GuidEquals {7f951dda-4ed3-4680-a7ca-43fe172d538d, 4633458b-17de-408a-b874-0445c86b69e6, b86a8fe4-44ce-4948-aee5-eccb2c155cd7, 76199698-9eea-4c19-bc75-cec21354c6b6, 0a9a7e1f-b9d0-4cc4-a60d-0319b160aaa3, b7e6dc6d-f1e8-4753-8033-0f276bb0955b, 090c5cfd-751d-490a-894a-3ce6f1109419, d5a91429-5739-47e2-a06b-3470a27159e7}))",
    ])
    error_message = "it grants and removes exactly the eight data roles the templates use"
  }
}
