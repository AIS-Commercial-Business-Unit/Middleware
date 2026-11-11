##############################################################################
# Logic Apps Standard — new parallel version
#
# ⚠️  APPLY GATE: count = 0 intentionally. This module MUST NOT be applied
# until DevOps confirms local testing (Functions Core Tools + Azurite) passes
# AND a sign-off entry exists in .squad/decisions.md.
# Changing count to 1 requires a PR with DevOps sign-off + Scribe decision entry.
# CI runs `terraform plan` only — never `terraform apply` — until gate is lifted.
#
# See: .squad/decisions/inbox/platform-logic-apps-terraform.md
##############################################################################

module "logic_apps_standard" {
  # count = 0  → module disabled (apply gate)
  # count = 1  → module enabled  (requires DevOps sign-off PR — see header)
  count  = 0
  source = "./modules/logic-apps-standard"

  name_prefix         = local.name_prefix
  location            = azurerm_resource_group.main.location
  resource_group_name = azurerm_resource_group.main.name

  # Workflow Standard WS1 — sufficient for dev/test; promote to WS2 for prod
  app_service_plan_sku = "WS1"

  # Reuse shared App Insights instance — no separate instance needed for v2
  appinsights_instrumentation_key = azurerm_application_insights.main.instrumentation_key
  appinsights_connection_string   = azurerm_application_insights.main.connection_string

  # Key Vault name for @Microsoft.KeyVault() references in app_settings
  key_vault_name = azurerm_key_vault.main.name

  # VNet integration — wire to a dedicated /28 subnet delegated to Microsoft.Web/serverFarms
  # Set null to deploy without VNet integration (not recommended for prod)
  vnet_integration_subnet_id = null  # TODO: Platform to provision delegation subnet

  # Service Bus managed connector — set to null if not used
  service_bus_namespace_id = null  # TODO: wire when connector workflows are defined

  tags = local.common_tags
}

##############################################################################
# Outputs (only populated when count = 1)
##############################################################################

output "logic_app_principal_id" {
  description = "Logic App Managed Identity principal_id — pass to Azure module for RBAC role assignments."
  value       = length(module.logic_apps_standard) > 0 ? module.logic_apps_standard[0].logic_app_principal_id : null
}

output "logic_app_default_hostname" {
  description = "Logic App default HTTPS hostname."
  value       = length(module.logic_apps_standard) > 0 ? module.logic_apps_standard[0].logic_app_default_hostname : null
}
