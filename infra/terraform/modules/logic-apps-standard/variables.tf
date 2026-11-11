##############################################################################
# Module variables — logic-apps-standard
##############################################################################

variable "name_prefix" {
  description = "Naming prefix shared across resources in this module (e.g. middleware-dev)."
  type        = string
}

variable "location" {
  description = "Azure region."
  type        = string
}

variable "resource_group_name" {
  description = "Resource group that owns all resources in this module."
  type        = string
}

variable "app_service_plan_sku" {
  description = "App Service Plan SKU for Logic Apps Standard. WS1 (dev/test), WS2/WS3 (prod)."
  type        = string
  default     = "WS1"

  validation {
    condition     = contains(["WS1", "WS2", "WS3"], var.app_service_plan_sku)
    error_message = "Logic Apps Standard requires WS1, WS2, or WS3."
  }
}

variable "appinsights_instrumentation_key" {
  description = "App Insights instrumentation key (from monitoring.tf or a dedicated instance)."
  type        = string
  sensitive   = true
}

variable "appinsights_connection_string" {
  description = "App Insights connection string."
  type        = string
  sensitive   = true
}

variable "key_vault_name" {
  description = "Name of the Key Vault used for Key Vault references in app_settings."
  type        = string
}

variable "vnet_integration_subnet_id" {
  description = "Subnet ID for VNet integration. Subnet must be delegated to Microsoft.Web/serverFarms. Set null to skip."
  type        = string
  default     = null
}

variable "service_bus_namespace_id" {
  description = "Service Bus namespace resource ID. Set null to skip managed connector creation."
  type        = string
  default     = null
}

variable "extra_app_settings" {
  description = "Additional app_settings key/value pairs merged into the Logic App configuration."
  type        = map(string)
  default     = {}
}

variable "tags" {
  description = "Tags to apply to all resources."
  type        = map(string)
  default     = {}
}
