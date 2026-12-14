# `factory previews-env` reads `dotenv` and writes each setting into .env (contract, "Deploy"). Never FACTORY_DEPLOYS:
# it is what turns deploys on, and that stays your choice.
output "dotenv" {
  description = "The .env settings this setup provides."
  value = merge(
    {
      AZURE_GH_CLIENT_ID    = azuread_application.github.client_id
      AZURE_TENANT_ID       = var.tenant_id
      AZURE_SUBSCRIPTION_ID = var.subscription_id
      # What each preview's Terraform run is given (the state account and the apply identity are factory/infra/tfstate's,
      # which names the account this way).
      TF_STATE_ACCOUNT      = "stfactorytf${substr(sha256(var.subscription_id), 0, 8)}"
      AZURE_APPLY_CLIENT_ID = data.azuread_service_principal.apply.client_id
      TF_PLATFORM           = local.platform_hcl
      TF_DEPLOYER_OBJECT_ID = azuread_service_principal.github.object_id
      # The server `factory platform` starts and stops (spec 24).
      FACTORY_PLATFORM_SERVER_ID = azurerm_postgresql_flexible_server.platform.id
    },
    local.external ? {
      ENTRA_APPLY_CLIENT_ID      = azuread_application.external_apply[0].client_id
      FACTORY_ENTRA_TENANT_ID    = var.external_tenant_id
      FACTORY_ENTRA_SUBDOMAIN    = split(".", data.azuread_domains.external[0].domains[0].domain_name)[0]
      FACTORY_ENTRA_USER_FLOW_ID = msgraph_resource.user_flow[0].id
    } : {},
  )
}

# A target with the auth add-on commits these in IaC/envs/{dev,staging,ephemeral}.tfvars (not secrets; J-022).
output "target_tfvars" {
  description = "The entra_external_* lines for an auth add-on target's tfvars."
  value = local.external ? join("\n", [
    "entra_external_tenant_id    = \"${var.external_tenant_id}\"",
    "entra_external_subdomain    = \"${split(".", data.azuread_domains.external[0].domains[0].domain_name)[0]}\"",
    "entra_external_user_flow_id = \"${msgraph_resource.user_flow[0].id}\"",
  ]) : null
}

# What every preview's Terraform run is given, with the state account and the apply identity (factory/infra/tfstate).
output "platform" {
  description = "The Terraform variable `platform`, as an HCL object: the shared platform previews attach to."
  value       = local.platform_hcl
}

output "deployer_object_id" {
  description = "The Terraform variable `deployer_object_id`: each preview's Key Vault grants the build's identity Secrets User, so that the schema step can read its connection string (Contributor is control-plane only)."
  value       = azuread_service_principal.github.object_id
}

output "external_apply_client_id" {
  description = "The app a preview's Terraform run signs in to the External tenant as. Null without one."
  value       = one(azuread_application.external_apply[*].client_id)
}
