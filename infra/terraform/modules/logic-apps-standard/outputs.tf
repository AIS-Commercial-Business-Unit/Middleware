##############################################################################
# Module outputs — logic-apps-standard
##############################################################################

output "logic_app_id" {
  description = "Resource ID of the Logic App Standard."
  value       = azurerm_logic_app_standard.main.id
}

output "logic_app_name" {
  description = "Name of the Logic App Standard."
  value       = azurerm_logic_app_standard.main.name
}

output "logic_app_default_hostname" {
  description = "Default HTTPS hostname of the Logic App Standard."
  value       = azurerm_logic_app_standard.main.default_hostname
}

output "logic_app_principal_id" {
  description = "System-assigned Managed Identity principal ID. Pass to Azure module for RBAC role assignments."
  value       = azurerm_logic_app_standard.main.identity[0].principal_id
}

output "storage_account_id" {
  description = "Resource ID of the Logic Apps state-store Storage Account."
  value       = azurerm_storage_account.logic_apps.id
}

output "storage_account_name" {
  description = "Name of the Logic Apps state-store Storage Account."
  value       = azurerm_storage_account.logic_apps.name
}

output "app_service_plan_id" {
  description = "Resource ID of the App Service Plan."
  value       = azurerm_service_plan.logic_apps.id
}
