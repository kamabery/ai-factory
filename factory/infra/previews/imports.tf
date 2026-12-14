# Adopting what an earlier setup made (setup-azure.ps1 and setup-platform.ps1, or the portal): each block imports one
# object when var.adopt names it, so a plan shows "to import" rather than "to add", and Azure is not touched. A fresh
# install leaves var.adopt empty. The ids are the providers' import ids (docs/DEPLOY.md, "Adopting an existing setup").
# Once imported, a block is a no-op; leave it.
import {
  for_each = { for k, v in var.adopt : k => v if k == "github_app" }
  to       = azuread_application.github
  id       = each.value
}

import {
  for_each = { for k, v in var.adopt : k => v if k == "github_sp" }
  to       = azuread_service_principal.github
  id       = each.value
}

import {
  for_each = { for k, v in var.adopt : k => v if k == "github_contributor" }
  to       = azurerm_role_assignment.github_contributor
  id       = each.value
}

import {
  for_each = { for k, v in var.adopt : k => v if k == "external_user_flow" }
  to       = msgraph_resource.user_flow[0]
  id       = each.value
}

import {
  for_each = { for k, v in var.adopt : k => v if k == "platform_rg" }
  to       = azurerm_resource_group.platform
  id       = each.value
}

import {
  for_each = { for k, v in var.adopt : k => v if k == "platform_log" }
  to       = azurerm_log_analytics_workspace.platform
  id       = each.value
}

import {
  for_each = { for k, v in var.adopt : k => v if k == "platform_env" }
  to       = azurerm_container_app_environment.platform
  id       = each.value
}

import {
  for_each = { for k, v in var.adopt : k => v if k == "platform_vault" }
  to       = azurerm_key_vault.platform
  id       = each.value
}

import {
  for_each = { for k, v in var.adopt : k => v if k == "vault_gh" }
  to       = azurerm_role_assignment.vault["gh"]
  id       = each.value
}

import {
  for_each = { for k, v in var.adopt : k => v if k == "vault_admin" }
  to       = azurerm_role_assignment.vault["admin"]
  id       = each.value
}

import {
  for_each = { for k, v in var.adopt : k => v if k == "postgres_secret" }
  to       = azurerm_key_vault_secret.postgres
  id       = each.value
}

import {
  for_each = { for k, v in var.adopt : k => v if k == "postgres" }
  to       = azurerm_postgresql_flexible_server.platform
  id       = each.value
}

import {
  for_each = { for k, v in var.adopt : k => v if k == "postgres_rule" }
  to       = azurerm_postgresql_flexible_server_firewall_rule.azure
  id       = each.value
}

import {
  for_each = { for k, v in var.adopt : k => v if k == "budget" }
  to       = azurerm_consumption_budget_subscription.previews
  id       = each.value
}
