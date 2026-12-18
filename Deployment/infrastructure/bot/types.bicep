// =============================================================================
// User-defined types for Deployment/infrastructure/bot/azuredeploy.bicep: the resource-naming and managed-identity
// shapes, and the Enterprise-mode (Phase 20) settings object.
//
// The Enterprise types mirror settings/enterprise.settings.json's "enterprise" object exactly —
// that file is the parameter's default, so any field added here must be added there too (and vice
// versa) or the template stops compiling.
//
// Types only — importing this file adds no resources and no nested deployment; the compiled ARM
// JSON is identical to declaring each type inline, which is what azuredeploy.bicep used to do.
// The types shared with Deployment/infrastructure/main.bicep live in ../types.bicep instead.
// =============================================================================

@export()
type resourceNamesType = {
  functionAppName: string
  appServicePlanName: string
  storageAccountName: string
  keyVaultName: string
  appInsightsName: string
  logAnalyticsWorkspaceName: string
  distributionRegistryTableName: string?
  entraCredentialRegistryTableName: string?
  eventGridSystemTopicName: string?
  eventGridSubscriptionName: string?
  userAssignedIdentityName: string?
  // Enterprise mode only: the user-assigned identity the Function App itself runs as. Separate
  // from userAssignedIdentityName above, which names the optional distribution identity.
  functionAppIdentityName: string?
  // Enterprise mode only: standard names for the NSG and route table attached to a private
  // endpoint subnet this deployment creates (enterprise.network.privateEndpointSubnetAddressPrefix).
  privateEndpointNsgName: string?
  privateEndpointRouteTableName: string?
}

@export()
type managedIdentitySettingsType = {
  type: 'SystemAssigned' | 'UserAssigned'
  userAssignedResourceId: string?
  clientId: string?
}

// 'FlexConsumption' (default) preserves today's behaviour exactly — appServicePlan.sku stays FC1
// and functionApp.properties.functionAppConfig stays populated. 'ElasticPremium' switches
// appServicePlan onto a Premium plan SKU and functionApp onto the classic siteConfig/app-settings
// runtime shape instead (functionAppConfig is Flex Consumption-only) — see azuredeploy.bicep's
// appServicePlan and functionApp resources for exactly what changes on that branch. This is NOT an
// in-place upgrade path for an already-deployed Flex Consumption app: Azure has no portal/CLI/ARM
// operation that converts one plan family to the other on an existing Function App — see
// docs/setup/enterprise/disaster-recovery.md's "Capacity knobs" section. The ElasticPremium branch
// has not been verified against a live deployment in this session.
@export()
type hostingPlanSettingsType = {
  type: 'FlexConsumption' | 'ElasticPremium'
  // Only consulted when type is 'ElasticPremium'. 'EP1' if omitted.
  premiumSku: ('EP1' | 'EP2' | 'EP3')?
}

// -----------------------------------------------------------------------------
// Enterprise mode (Phase 20). These types mirror settings/enterprise.settings.json's
// "enterprise" object exactly — that file is this parameter's default, so any field added
// here must be added there too (and vice versa) or the template stops compiling.
//
// Free-text fields are deliberately plain `string` rather than union types: the value comes
// from loadJsonContent() at compile time, and Deployment/Deploy.ps1 already validates the allowed
// values with far better error messages than a Bicep type mismatch produces.
// -----------------------------------------------------------------------------

@export()
type enterpriseVnetType = {
  // The EXISTING virtual network holding both subnets below. Never created by this deployment —
  // in an Enterprise Scale landing zone the platform team owns it. The only change ever made to
  // it is adding the private endpoint subnet, and only when privateEndpointSubnetAddressPrefix
  // below asks for that.
  resourceGroup: string
  name: string
  // Only needed when the VNet lives in a different subscription than this deployment.
  subscriptionId: string?
}

@export()
type enterprisePrivateEndpointSubnetStatusType = {
  nsgExists: bool
  routeTableExists: bool
}

@export()
type enterpriseNetworkType = {
  vnet: enterpriseVnetType
  // Outbound VNet integration subnet. Must be empty and delegated to 'Microsoft.App/environments'
  // (Flex Consumption's requirement).
  integrationSubnetName: string
  // Subnet holding the bot's inbound private endpoints (Function App, Key Vault, storage
  // blob/queue/table).
  privateEndpointSubnetName: string
  // Optional. Set (CIDR, e.g. '10.0.1.0/27') only when privateEndpointSubnetName does NOT exist
  // yet: the deployment then creates it in the VNet (modules/private_endpoint_subnet.bicep).
  // Empty or absent = the subnet already exists. Deploy.ps1 -Enterprise clears it when the
  // subnet is already there, so re-running a deployment never rewrites an existing subnet.
  privateEndpointSubnetAddressPrefix: string?
  // Optional, only used when the subnet is created (above). The NSG and route table attached to
  // the new subnet, in the VNet's resource group. Empty or absent = AutoCert's naming standard
  // (resourceNames.privateEndpointNsgName / privateEndpointRouteTableName). A name that already
  // exists there is attached as it is and never modified (see privateEndpointSubnetStatus).
  privateEndpointSubnetNsgName: string?
  privateEndpointSubnetRouteTableName: string?
  // Set by Deploy.ps1 -Enterprise's preflight and by the portal form, not by hand: whether the two
  // names above already exist. Absent = neither exists, both are created.
  privateEndpointSubnetStatus: enterprisePrivateEndpointSubnetStatusType?
  // Function App's vnetRouteAllEnabled — true routes ALL outbound traffic through the
  // integration subnet, and therefore through whatever route table the platform team put on it.
  routeAllTrafficThroughVnet: bool
}

@export()
type enterprisePrivateDnsZonesType = {
  // 'existing' -> this deployment attaches a privateDnsZoneGroup pointing at the zones below,
  //              creating whichever of the five zones (and their VNet link) Deployment/Deploy.ps1
  //              -Enterprise's preflight (see zoneStatus below) found missing, and referencing the
  //              rest untouched.
  // 'policy'   -> an Azure Policy DeployIfNotExists assignment owns DNS registration instead, and
  //              private endpoints are created without a zone group. zoneStatus is not consulted.
  mode: string
  resourceGroup: string
  sites: string
  vault: string
  blob: string
  queue: string
  table: string
  subscriptionId: string?
  // Populated by Deployment/Deploy.ps1 -Enterprise's preflight, one entry per zone above; absent
  // (e.g. a raw `az deployment sub create` that bypasses Deploy.ps1) means every zone is treated
  // as already existing and already linked, preserving the original bring-your-own-only behaviour
  // — this deployment only ever creates a zone/link when Deploy.ps1 has just confirmed it is
  // actually missing, never as a blind default.
  zoneStatus: privateDnsZoneStatusType?
}

@export()
type privateDnsZoneStatusEntryType = {
  exists: bool
  vnetLinked: bool
}

@export()
type privateDnsZoneStatusType = {
  sites: privateDnsZoneStatusEntryType
  vault: privateDnsZoneStatusEntryType
  blob: privateDnsZoneStatusEntryType
  queue: privateDnsZoneStatusEntryType
  table: privateDnsZoneStatusEntryType
}

@export()
type enterpriseMonitoringType = {
  // Full ARM resource ID of the platform-owned Log Analytics workspace every diagnostic setting
  // targets. Deployment/Deploy.ps1 -Enterprise merges this straight into main.bicep's monitoring
  // parameter (createNew forced false), so Enterprise deployments never create their own workspace.
  logAnalyticsWorkspaceResourceId: string
  diagnosticsRetentionDays: int
  // Either an existing action group, or e-mail addresses for one this deployment creates.
  actionGroupResourceId: string
  alertEmails: string[]
}

@export()
type enterpriseIdentityType = {
  // Empty (recommended) -> this deployment creates the user-assigned managed identity itself.
  // Flex Consumption needs a user-assigned identity because its deployment-storage container has
  // to authenticate before a system-assigned identity would exist.
  userAssignedIdentityResourceId: string
}

// Shared by both deployment modes (Phase 40 Part 1) — standard mode reads this shape from
// settings/default.settings.json's own top-level "authentication" section, Enterprise mode from
// enterprise.settings.json's "enterprise.authentication". Kept a single type (rather than one per
// mode) so both are created and kept in sync by the same Deployment/Pre-install.ps1 script.
@export()
type authenticationType = {
  // The Entra ID app registration fronting the web UI via App Service Authentication ("Easy
  // Auth"). Distinct from default.settings.json's entraReaderApp/entraSubTenant apps, which are
  // about Graph access rather than about who may operate the bot. Deployment/Deploy.ps1 does
  // automatically add the bot as an Owner of this app registration too (see
  // Deployment/settings/resources/entraid.settings.json), so it can manage its own credentials if it ever needs
  // any — today it has none.
  tenantId: string
  clientId: string
  allowedAudiences: string[]
  // Activates the app-role checks in Services/AppRoleService.cs. False means any authenticated
  // tenant user can operate the bot.
  requireAppRoles: bool
}

@export()
type enterpriseDataProtectionType = {
  // 'Standard_ZRS' (default) / 'Standard_LRS' / 'Standard_GZRS'.
  storageSku: string
  // 'premium' (default, HSM-backed keys available) / 'standard'.
  keyVaultSku: string
  // IRREVERSIBLE once enabled on a vault. Applies only to a vault this deployment creates.
  enablePurgeProtection: bool
  softDeleteRetentionInDays: int
}

@export()
type enterpriseSettingsType = {
  enabled: bool
  network: enterpriseNetworkType
  privateDnsZones: enterprisePrivateDnsZonesType
  monitoring: enterpriseMonitoringType
  identity: enterpriseIdentityType
  authentication: authenticationType
  dataProtection: enterpriseDataProtectionType
}
