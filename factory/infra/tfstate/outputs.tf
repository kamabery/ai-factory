output "storage_account" {
  description = "The state account's name: every azurerm backend's storage_account_name."
  value       = azurerm_storage_account.tfstate.name
}

output "apply_client_id" {
  description = "The apply identity's client id, which the locked workflow signs in as."
  value       = azuread_application.apply.client_id
}
