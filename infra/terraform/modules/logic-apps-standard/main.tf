##############################################################################
# Module: logic-apps-standard
#
# Provisions a Logic Apps Standard (workflow app) alongside its required
# Azure resources.
#
# ⚠️  APPLY GATE — this module is WRITTEN but NOT applied until DevOps
# confirms local-test sign-off (Functions Core Tools + Azurite). See
# squad decision: platform-logic-apps-terraform.
#
# Dependency: azurerm >= 3.100 (inherited from root module).
##############################################################################

##############################################################################
# App Service Plan — Workflow Standard SKU
# Logic Apps Standard runs on App Service Plan os_type=Windows, sku=WS1/WS2/WS3.
# WS1 is the entry tier; promote to WS2/WS3 for production throughput.
##############################################################################

resource "azurerm_service_plan" "logic_apps" {
  name                = "asp-${var.name_prefix}-logic"
  location            = var.location
  resource_group_name = var.resource_group_name
  os_type             = "Windows"                   # Logic Apps Standard is Windows-based
  sku_name            = var.app_service_plan_sku    # WS1 default; override for prod

  tags = var.tags
}

##############################################################################
# Storage Account — Logic Apps Standard state store
# Logic Apps Standard requires a dedicated Storage Account for workflow state,
# run history, and internal queues. Azurite substitutes for this locally.
# Separate from the existing file-processing storage account in storage.tf.
##############################################################################

resource "azurerm_storage_account" "logic_apps" {
  name                     = "st${replace(var.name_prefix, "-", "")}logicwf"
  location                 = var.location
  resource_group_name      = var.resource_group_name
  account_tier             = "Standard"
  account_replication_type = "LRS"
  min_tls_version          = "TLS1_2"

  allow_nested_items_to_be_public = false

  blob_properties {
    delete_retention_policy {
      days = 7
    }
  }

  tags = var.tags
}

##############################################################################
# Logic App Standard
# azurerm_logic_app_standard creates kind=functionapp,workflowapp on the
# App Service Plan above.
##############################################################################

resource "azurerm_logic_app_standard" "main" {
  name                       = "logic-${var.name_prefix}"
  location                   = var.location
  resource_group_name        = var.resource_group_name
  app_service_plan_id        = azurerm_service_plan.logic_apps.id
  storage_account_name       = azurerm_storage_account.logic_apps.name
  storage_account_access_key = azurerm_storage_account.logic_apps.primary_access_key
  https_only                 = true
  version                    = "~4"

  # System-assigned Managed Identity — RBAC role assignments are owned by the
  # Azure module (azure charter boundary). This module exposes the principal_id
  # as an output so Azure can wire it up.
  identity {
    type = "SystemAssigned"
  }

  site_config {
    always_on = true
  }

  app_settings = merge(
    {
      APPINSIGHTS_INSTRUMENTATIONKEY        = var.appinsights_instrumentation_key
      APPLICATIONINSIGHTS_CONNECTION_STRING = var.appinsights_connection_string

      # Key Vault references — values never appear in plaintext in app_settings.
      # Azure module must grant the Logic App MI "Key Vault Secrets User" on the vault
      # before apply; otherwise startup fails with a Key Vault reference resolution error.
    },
    var.extra_app_settings
  )

  tags = var.tags
}

##############################################################################
# VNet integration (optional)
# Connects Logic App outbound traffic to the shared VNet so it can reach
# AKS-hosted backends and private endpoints without crossing the internet.
# Subnet must be delegated to Microsoft.Web/serverFarms and must not overlap
# with the AKS subnet. Delegation and CIDR selection → Platform decides;
# private endpoint wiring → Azure module.
##############################################################################

resource "azurerm_app_service_virtual_network_swift_connection" "logic_apps" {
  count          = var.vnet_integration_subnet_id != null ? 1 : 0
  app_service_id = azurerm_logic_app_standard.main.id
  subnet_id      = var.vnet_integration_subnet_id
}

##############################################################################
# API Connections (managed connectors)
# ⚠️  SECRETS FLAG: managed connector resources embed OAuth/SAS tokens in their
# ARM representation. Use Key Vault references for all parameter_values;
# never commit plaintext credentials. RBAC specifics for each connector
# (e.g. Service Bus Data Sender/Receiver) → defer to Azure module.
##############################################################################

data "azurerm_managed_api" "service_bus" {
  count    = var.service_bus_namespace_id != null ? 1 : 0
  name     = "servicebus"
  location = var.location
}

resource "azurerm_api_connection" "service_bus" {
  count               = var.service_bus_namespace_id != null ? 1 : 0
  name                = "conn-servicebus-${var.name_prefix}"
  resource_group_name = var.resource_group_name
  managed_api_id      = data.azurerm_managed_api.service_bus[0].id
  display_name        = "Service Bus — ${var.name_prefix}"

  # Connection string sourced from Key Vault at apply time — never hardcoded here.
  # Azure module writes the secret; this module references it by name.
  parameter_values = {
    connectionString = "@Microsoft.KeyVault(VaultName=${var.key_vault_name};SecretName=logic-apps-servicebus-connection-string)"
  }

  tags = var.tags

  lifecycle {
    # parameter_values may be updated out-of-band (e.g. secret rotation);
    # ignore drift to prevent noisy plan diffs.
    ignore_changes = [parameter_values]
  }
}
