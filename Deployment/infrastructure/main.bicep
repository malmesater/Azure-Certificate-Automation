targetScope = 'subscription'

// =============================================================================
// Naming is driven entirely by settings/naming.settings.json (see Deployment/docs/reference/naming.md).
// You should not need to edit resource names in this file or in the parameter
// files anymore. Change prefix/suffix/abbreviations/product in the settings
// file and every derived name below updates automatically.
// =============================================================================

var namingSettings = loadJsonContent('../settings/naming.settings.json')

// namingOverrides (below) replaces individual naming.* fields at deploy time. Deploy.ps1 never sets
// it — the settings file is the whole story there — but a portal deployment (the "Deploy to Azure"
// button, uiFormDefinition.json) has no settings file of its own to edit, so it asks for the
// prefix/region code/environment instead and passes them here.
var settings = union(namingSettings, { naming: union(namingSettings.naming, namingOverrides) })

// -----------------------------------------------------------------------------
// Functional parameters (secrets + behaviour). Naming has moved to settings.
// -----------------------------------------------------------------------------

@description('Azure region for the resource group and all deployed resources.')
param location string

@description('When true, this template creates the resource group. Set to false when deploying into a resource group that already exists.')
param createResourceGroups bool = true

@description('Optional overrides for settings/naming.settings.json\'s "naming" section, e.g. { "customerPrefix": "fabrikam", "regionCode": "auto", "instance": "02", "environment": "p" }. Empty (the default) uses the settings file as it is. Used by the portal\'s "Deploy to Azure" form, which has no settings file to edit.')
param namingOverrides object = {}

@description('Tags to apply to the resource group itself.')
param resourceGroupTags object = {}

@description('Managed-identity configuration for the Bot Function App.')
param managedIdentity object = {
  type: 'SystemAssigned'
}

@description('Key Vault deployment target: create new, or reference an EXISTING vault this deployment does not own to grant the bot access to instead. Defaults to settings/default.settings.json keyVault — leave name empty there (the default) to create a new vault, named per naming.settings.json, alongside the bot\'s own resources; ARM creates it if absent and simply updates it in place on every redeploy if it already exists, so no separate detection step is needed. Set name (+ resourceGroup, and optionally subscriptionId if it lives in a different subscription) to instead reference an EXISTING vault this deployment must not create or modify — e.g. one shared across multiple bots, or owned by another team. Where a NEW vault actually lands (resource group/subscription) is governed separately by placement.keyVault at the bottom of settings/default.settings.json.')
param keyVault keyVaultSettingsType = {
  createNew: empty(loadJsonContent('../settings/default.settings.json').keyVault.name)
  existing: loadJsonContent('../settings/default.settings.json').keyVault
}

@description('Monitoring configuration (App Insights + Log Analytics): create a new Log Analytics workspace, or attach to an EXISTING one instead. Defaults to settings/default.settings.json monitoring. Deployment/Deploy.ps1 -Enterprise overrides this whole parameter with enterprise.monitoring.logAnalyticsWorkspaceResourceId (createNew forced false) before calling Azure, since centralised logging is mandatory there — this default is only ever used on the standard path or when Enterprise mode is off. When a new workspace IS created, placement.logAnalytics decides which resource group/subscription it actually lands in — see that parameter below.')
param monitoring monitoringSettingsType = loadJsonContent('../settings/default.settings.json').monitoring

@description('ADVANCED, rarely needed: redirects one or more of the four pieces this deployment creates — compute (Function App/Plan/App Insights), storage, Key Vault, and Log Analytics — into a resource group/subscription this deployment does not otherwise own, e.g. a platform team\'s pre-vended hub resource group in a hub-and-spoke topology. It is NOT the same thing as the keyVault/monitoring existing-vs-new toggles above: this only ever concerns where a piece THIS deployment creates gets placed, never a resource it merely references. The Azure region stays the single shared `location` parameter regardless of placement. Leaving every component\'s resourceGroup/subscriptionId empty (the default) reproduces today\'s single-resource-group behaviour exactly: everything lands in botResourceGroupName, in this deployment\'s own subscription — most deployments never need to touch this parameter at all. To redirect a piece: set subscriptionId alone to keep the same naming-standard botResourceGroupName but land it in a different (not-owned) subscription, or set resourceGroup (optionally with subscriptionId) to land it in an explicitly named (not-owned) resource group instead. createResourceGroup: null (the default) inherits the top-level createResourceGroups flag; set it explicitly per component when this deployment must not create the not-owned resource group itself. Only consulted for Key Vault/Log Analytics when this deployment actually creates that resource (keyVault.createNew / monitoring.createNew). Defaults to settings/default.settings.json placement, kept at the bottom of that file since it is the advanced/rarely-touched knob.')
param placement placementSettingsType = loadJsonContent('../settings/default.settings.json').placement

@description('Key Vault SKU name.')
@allowed([
  'standard'
  'premium'
])
param keyVaultSkuName string = 'standard'

@description('Release channel (Phase 35) this deployment tracks: "stable" or "preview". Determines which release-storage container AutoCert__Release__ContainerName points at, and is itself recorded as AutoCert__Release__Channel so Deployment/Update.ps1 can auto-detect it later without needing -Channel passed on every routine update. Defaults to "stable" — a deployment always starts safe; preview is a deliberate opt-in, made by passing -Channel preview to Deployment/Deploy.ps1.')
@allowed([
  'stable'
  'preview'
])
param channel string = 'stable'

@description('Zip package URI deployed to the Bot Function App. Leave empty to provision infrastructure only.')
param appPackageUri string = ''

@description('Extra name/value pairs appended to the Bot Function App settings. The distribution registry settings are added automatically by this orchestrator.')
param botAdditionalAppSettings appSettingType[] = []

@description('Azure DNS zones this bot is allowed to manage via DNS-01 challenges (AzureDns provider only) — resourceGroup + name of each EXISTING zone (subscriptionId optional, defaults to this deployment\'s own subscription). The Function App identity is granted "DNS Zone Contributor" scoped to exactly these zones — nothing broader. Defaults to settings/default.settings.json dnsZones.')
param dnsZones dnsZoneType[] = loadJsonContent('../settings/default.settings.json').dnsZones

@description('Additional, pre-existing Azure Key Vaults this bot fully manages certificates in — equivalent "home" vaults beyond its own: it can issue new certificates directly into them, and renews/distributes from there via the daily polling timer (no Event Grid subscription is created on these, unlike the bot\'s own vault). resourceGroup + name of each EXISTING vault (subscriptionId optional, defaults to this deployment\'s own subscription). The Function App identity is granted the same "Key Vault Certificates Officer" + "Key Vault Secrets Officer" + "Key Vault Contributor" roles it holds on its own vault, scoped to exactly these vaults — nothing broader. Defaults to settings/default.settings.json managedKeyVaults.')
param managedKeyVaults managedKeyVaultType[] = loadJsonContent('../settings/default.settings.json').managedKeyVaults

@description('Azure App Service sites this bot is allowed to push renewed certificates to (azure.app-service distribution target type) — resourceGroup + name of each EXISTING site (subscriptionId optional, defaults to this deployment\'s own subscription). The Function App identity is granted "Website Contributor" scoped to each site\'s resource group — see Deployment/infrastructure/bot/modules/appservice_rbac.bicep for why this is resource-group- rather than site-scoped. Defaults to settings/resources/appservice.settings.json appServiceSites.')
param appServiceSites appServiceSiteType[] = loadJsonContent('../settings/resources/appservice.settings.json').appServiceSites

@description('Azure Front Door / CDN (Standard/Premium) profiles this bot is allowed to push renewed certificates to (azure.front-door distribution target type) — resourceGroup + name of each EXISTING profile (subscriptionId optional, defaults to this deployment\'s own subscription). The Function App identity is granted "CDN Profile Contributor" scoped to each profile itself — see Deployment/infrastructure/bot/modules/frontdoor_rbac.bicep. Defaults to settings/resources/frontdoor.settings.json frontDoorProfiles.')
param frontDoorProfiles frontDoorProfileType[] = loadJsonContent('../settings/resources/frontdoor.settings.json').frontDoorProfiles

@description('Azure Application Gateways this bot is allowed to push renewed certificates to (azure.application-gateway distribution target type) — resourceGroup + name of each EXISTING gateway (subscriptionId optional, defaults to this deployment\'s own subscription). The Function App identity is granted "Network Contributor" scoped to each gateway itself — see Deployment/infrastructure/bot/modules/applicationgateway_rbac.bicep. NOTE: the gateway itself also needs its OWN user-assigned managed identity attached (a manual prerequisite this deployment cannot do), with "Key Vault Secrets User" on the certificate\'s Key Vault — set identityName on the gateway\'s entry to have that Key Vault role granted automatically (see settings/resources/appgw.settings.json\'s _applicationGateways_comment). Defaults to settings/resources/appgw.settings.json applicationGateways.')
param applicationGateways applicationGatewayType[] = loadJsonContent('../settings/resources/appgw.settings.json').applicationGateways

@description('Azure API Management services this bot is allowed to push renewed certificates to (azure.api-management distribution target type) — resourceGroup + name of each EXISTING service (subscriptionId optional, defaults to this deployment\'s own subscription). The Function App identity is granted "API Management Service Contributor" scoped to each service itself — see Deployment/infrastructure/bot/modules/apim_rbac.bicep. NOTE: the service itself also needs its OWN system- or user-assigned managed identity with "Key Vault Secrets User" on the certificate\'s Key Vault — enabling that identity is a manual prerequisite, but set keyVaultIdentity: "system" (or identityName) on the entry and this deployment grants it Key Vault Secrets User on the bot\'s own vault plus the vaults in that entry\'s keyVaults (see settings/resources/apim.settings.json\'s _apiManagementServices_comment), and only applies to targets using the "keyVaultReference" certificate source (the default). Defaults to settings/resources/apim.settings.json apiManagementServices.')
param apiManagementServices apiManagementServiceType[] = loadJsonContent('../settings/resources/apim.settings.json').apiManagementServices

@description('Azure Container Apps this bot is allowed to push renewed certificates to (azure.container-apps distribution target type) — resourceGroup + name of each EXISTING app plus the name of the EXISTING Managed Environment its custom domain certificate is uploaded to (subscriptionId/environmentResourceGroup/environmentSubscriptionId optional, defaulting to the app\'s own resourceGroup/subscription). Two separate role grants follow — see Deployment/infrastructure/bot/modules/containerapp_rbac.bicep (generic Contributor, scoped to the app itself) and Deployment/infrastructure/bot/modules/containerapp_environment_rbac.bicep ("Container Apps ManagedEnvironments Contributor", scoped to the environment). NOTE: the Managed Environment itself also needs its OWN system- or user-assigned managed identity with "Key Vault Secrets User" on the certificate\'s Key Vault — enabling that identity is a manual prerequisite, but set keyVaultIdentity: "system" (or identityName) on the entry and this deployment grants it Key Vault Secrets User on the bot\'s own vault plus the vaults in that entry\'s keyVaults (see settings/resources/containerapps.settings.json\'s _containerApps_comment), and only applies to targets using the "keyVaultReference" certificate source (the default). Defaults to settings/resources/containerapps.settings.json containerApps.')
param containerApps containerAppType[] = loadJsonContent('../settings/resources/containerapps.settings.json').containerApps

@description('Azure Kubernetes Service (AKS) clusters this bot is allowed to push renewed certificates to (azure.aks distribution target type, via the Secrets Store CSI Driver\'s SecretProviderClass) — resourceGroup + name of each EXISTING cluster (subscriptionId optional, defaults to this deployment\'s own subscription). Two role grants follow — see Deployment/infrastructure/bot/modules/aks_credentials_rbac.bicep and Deployment/infrastructure/bot/modules/aks_secretproviderclass_rbac.bicep (a custom role + Azure ABAC condition — currently a PREVIEW feature). NOTE: the cluster itself must already have managed Microsoft Entra ID integration AND Azure RBAC for Kubernetes Authorization enabled, plus a workload identity federated with a ServiceAccount in the target namespace — manual, one-time prerequisites this deployment cannot grant (see settings/resources/aks.settings.json\'s _aksClusters_comment). Defaults to settings/resources/aks.settings.json aksClusters.')
param aksClusters aksClusterType[] = loadJsonContent('../settings/resources/aks.settings.json').aksClusters

@description('Azure Arc-enabled Linux machines this bot is allowed to push renewed certificates to (arc.linux.nginx / arc.linux.apache2 distribution target types) — resourceGroup + name of each EXISTING machine, plus that machine\'s own managed-identity principalId (subscriptionId optional, defaults to this deployment\'s own subscription). Grants flow both ways — see Deployment/infrastructure/bot/modules/arcmachine_rbac.bicep and Deployment/infrastructure/bot/modules/arcmachine_keyvault_access.bicep. Defaults to settings/resources/arc.settings.json arcMachines.')
param arcMachines arcMachineType[] = loadJsonContent('../settings/resources/arc.settings.json').arcMachines

@description('Azure Virtual Machines this bot is allowed to push renewed certificates to (azure.vm.linux.nginx / azure.vm.linux.apache2 / azure.vm.windows.iis distribution target types) — resourceGroup + name of each EXISTING VM, plus that VM\'s own managed-identity principalId (subscriptionId optional, defaults to this deployment\'s own subscription). Grants flow both ways — see Deployment/infrastructure/bot/modules/virtualmachine_rbac.bicep and Deployment/infrastructure/bot/modules/arcmachine_keyvault_access.bicep (reused as-is). Defaults to settings/resources/vm.settings.json virtualMachines.')
param virtualMachines virtualMachineType[] = loadJsonContent('../settings/resources/vm.settings.json').virtualMachines
@description('Full ARM resource ID of the release storage account Development/Release.ps1 publishes to. The Function App identity is granted read-only "Storage Blob Data Reader" scoped to exactly this storage account, so it can periodically check for a newer release. Defaults to settings/release.settings.json release section (release.subscriptionId is optional — defaults to this deployment\'s own subscription if the release storage account lives in a different one, set it explicitly). Must already exist — run Development/Release.ps1 at least once before your first deploy.')
param releaseStorageAccountResourceId string = resourceId(
  empty(loadJsonContent('../settings/release.settings.json').release.?subscriptionId ?? '') ? subscription().subscriptionId : loadJsonContent('../settings/release.settings.json').release.subscriptionId,
  loadJsonContent('../settings/release.settings.json').release.resourceGroup,
  'Microsoft.Storage/storageAccounts',
  loadJsonContent('../settings/release.settings.json').release.storageAccountName
)

@description('Tags to apply to resources, keyed by resource type.')
param botTagsByResource object = {}

@description('When true, deploys the Event Grid System Topic + subscription that forward Key Vault version events to the Function App.')
param enableEventGridBridge bool = false

@description('Function name that receives Event Grid deliveries.')
param eventGridTargetFunctionName string = 'KeyVaultSecretNewVersionEventHandler'

@description('When true, provisions a dedicated User-Assigned Managed Identity for distribution operations.')
param deployDistributionUserAssignedIdentity bool = false

@description('Tenant ID of an OPTIONAL separate Entra ID app registration used only for read-only Microsoft Graph listing (App Registrations/Enterprise Applications pages + the daily directory sync) — an alternate bootstrap path for tenants that haven\'t (yet) admin-consented Application.ReadWrite.OwnedBy on the bot\'s own managed identity. Leave empty (default, from settings/default.settings.json entraReaderApp) to skip — the bot then relies solely on its own managed identity for every Graph call, as before. See docs/setup/entra-id/requirements.md.')
param entraReaderAppTenantId string = loadJsonContent('../settings/default.settings.json').entraReaderApp.tenantId

@description('Application (client) ID of the optional Entra reader app above. Defaults to settings/default.settings.json entraReaderApp.')
param entraReaderAppApplicationId string = loadJsonContent('../settings/default.settings.json').entraReaderApp.applicationId

@secure()
@description('Client SECRET VALUE for the optional Entra reader app above. Deliberately NOT defaulted from settings/default.settings.json (a settings file that is read at compile time) — set it in main.parameters.json instead (git-ignored). When non-empty, it is written into the bot\'s own Key Vault as \'entra-reader-app-client-secret\' on deploy; left empty (default), no reader-app secret is provisioned.')
param entraReaderAppClientSecret string = ''

@description('Tenant ID of an OPTIONAL separate Entra ID app registration living in a DIFFERENT ("sub-") tenant than this deployment, used to read AND rotate secrets/certificates on objects there — e.g. an Entra ID External Tenant for public-facing services. Leave empty (default, from settings/default.settings.json entraSubTenant) to skip. See docs/setup/entra-id/requirements.md#4-optional-rotate-credentials-in-a-separate-sub--tenant.')
param entraSubTenantAppTenantId string = loadJsonContent('../settings/default.settings.json').entraSubTenant.tenantId

@description('Application (client) ID of the optional Entra sub-tenant app above. Defaults to settings/default.settings.json entraSubTenant.')
param entraSubTenantAppApplicationId string = loadJsonContent('../settings/default.settings.json').entraSubTenant.applicationId

@description('Friendly label for the optional Entra sub-tenant app above, shown in the web UI\'s Tenant column. Defaults to settings/default.settings.json entraSubTenant.')
param entraSubTenantAppDisplayName string = loadJsonContent('../settings/default.settings.json').entraSubTenant.displayName

@secure()
@description('Client SECRET VALUE for the optional Entra sub-tenant app above. Deliberately NOT defaulted from settings/default.settings.json (a settings file that is read at compile time) — set it in main.parameters.json instead (git-ignored). When non-empty, it is written into the bot\'s own Key Vault as \'entra-subtenant-app-client-secret\' on deploy; left empty (default), no sub-tenant secret is provisioned.')
param entraSubTenantAppClientSecret string = ''

@description('Enterprise deployment mode (Phase 20) — network isolation, secretless storage, and centralised diagnostics, aligned with the Well-Architected Framework and Enterprise Scale landing zones. Defaults to settings/enterprise.settings.json enterprise, whose default \'enabled\' value is false, so a plain deployment of this template is completely unaffected. Deployment/Deploy.ps1 -Enterprise flips \'enabled\' to true for that deployment and validates every mandatory field before calling Azure. Passed straight through to bot/azuredeploy.bicep, which owns the type definition. See docs/setup/enterprise/README.md.')
param enterprise object = loadJsonContent('../settings/enterprise.settings.json').enterprise

@description('App Service Authentication ("Easy Auth") configuration for the standard deployment path, shared with Enterprise mode\'s equivalent enterprise.authentication (Phase 40 Part 1) — see bot/azuredeploy.bicep\'s authenticationType for the shape and its effectiveAuthentication variable for how the two are reconciled. Defaults to settings/default.settings.json\'s authentication section, whose default clientId is empty, so a plain deployment is completely unaffected until Deployment/Pre-install.ps1 has been run and this is filled in.')
param authentication object = loadJsonContent('../settings/default.settings.json').authentication

@description('Compute plan for the bot Function App: Flex Consumption (default) or Elastic Premium. Defaults to settings/default.settings.json hostingPlan, whose default type is "FlexConsumption", so a plain deployment is completely unaffected. See bot/azuredeploy.bicep\'s hostingPlanSettingsType and docs/setup/enterprise/disaster-recovery.md\'s "Capacity knobs" section — switching this does NOT upgrade an already-deployed Function App in place.')
param hostingPlan object = loadJsonContent('../settings/default.settings.json').hostingPlan

// -----------------------------------------------------------------------------
// Types
// -----------------------------------------------------------------------------

// Distribution-target and app-setting shapes, shared with Deployment/infrastructure/bot/azuredeploy.bicep.
import {
  aksClusterType
  apiManagementServiceType
  appServiceSiteType
  appSettingType
  applicationGatewayType
  arcMachineType
  containerAppType
  dnsZoneType
  frontDoorProfileType
  managedKeyVaultType
  virtualMachineType
} from 'types.bicep'

type keyVaultSettingsType = {
  createNew: bool
  existing: existingKeyVaultType?
}

type existingKeyVaultType = {
  subscriptionId: string?
  resourceGroup: string
  name: string
}

// Log Analytics createNew/existing toggle — same shape as keyVaultSettingsType above. Formalizes
// what used to be a single hardcoded default (`{ createLogAnalyticsWorkspace: true }`) with no
// settings.json backing into a proper settings-driven, existing-vs-new toggle, so standard-mode
// deployments can also attach to a shared/hub workspace without adopting full Enterprise mode.
type monitoringSettingsType = {
  createNew: bool
  existingWorkspaceResourceId: string?
}

// ADVANCED: redirects one of the four pieces this deployment CREATES into a resource
// group/subscription it does not otherwise own (e.g. a platform-vended hub resource group) —
// never used for a resource this deployment merely references (that's keyVault.existing /
// monitoring.existingWorkspaceResourceId above, a completely separate concept). createResourceGroup
// lets a component opt in/out of resource-group creation independently of the top-level
// createResourceGroups flag (null inherits it). subscriptionId with resourceGroup left empty is a
// deliberate third shape (see computeResourceGroup/storageResourceGroup/keyVaultPlacementResourceGroup/
// logAnalyticsPlacementResourceGroup below): it falls back to botResourceGroupName — the same
// naming-standard name used when placement is left at its default — just created/referenced in the
// given (not-owned) subscription instead of this deployment's own.
type placementType = {
  resourceGroup: string
  subscriptionId: string?
  createResourceGroup: bool?
}

type placementSettingsType = {
  compute: placementType
  storage: placementType
  keyVault: placementType
  logAnalytics: placementType
}

// =============================================================================
// Naming engine — pure string derivation from settings. No edits needed here.
// =============================================================================

var n = settings.naming
var abbr = settings.abbreviations

var cp = n.customerPrefix
var sep = n.?separator ?? '-'
var suffix = n.?suffix ?? ''
var workload = n.workload
var shortWorkload = n.?shortWorkload ?? n.workload
// regionCode 'auto' (or empty) derives the code from the deployment's location via
// regionCodes.json, e.g. swedencentral -> sc. A region missing there falls back to the first
// three letters of its name.
var regionCodes = loadJsonContent('regionCodes.json')
var regionCodeSetting = n.?regionCode ?? 'auto'
var regionCode = empty(regionCodeSetting) || regionCodeSetting == 'auto'
  ? (regionCodes[?toLower(location)] ?? take(toLower(location), 3))
  : regionCodeSetting
var instance = n.?instance ?? '01'
var envToken = n.environment

// The instance token for names that historically left it out (resource group, storage account).
// Empty for instance 01, so every existing deployment keeps its names; any other instance gets
// its own resource group and storage account instead of sharing instance 01's.
var instanceToken = instance == '01' ? '' : instance

// Unique token: deterministic per subscription+workload+env unless a fixed seed
// is supplied in settings.
var uniqueSeed = (n.?uniqueSeed ?? 'auto') == 'auto'
  ? uniqueString(subscription().id, workload, envToken)
  : n.uniqueSeed
var unique = toLower(take(uniqueSeed, n.?uniqueLength ?? 6))

var appendUnique = settings.?appendUniqueTo ?? []
var uFunc = contains(appendUnique, 'functionApp') ? unique : ''
var uStorage = contains(appendUnique, 'storageAccount') ? unique : ''
var uKeyVault = contains(appendUnique, 'keyVault') ? unique : ''
var uPlan = contains(appendUnique, 'appServicePlan') ? unique : ''
var uInsights = contains(appendUnique, 'appInsights') ? unique : ''
var uLog = contains(appendUnique, 'logAnalytics') ? unique : ''

// Dash-joined name from an ordered list of tokens, dropping empty ones.
func joinName(parts string[], separator string) string =>
  join(filter(parts, part => !empty(part)), separator)

// Storage-safe name: lowercase, alphanumeric only, max 24 chars.
func storageName(parts string[]) string =>
  take(toLower(replace(join(filter(parts, part => !empty(part)), ''), '-', '')), 24)

// -- Bot stack names ----------------------------------------------------------
// Standard pattern: <cp>-<abbr>-<workload>-<regionCode>-<instance>-<env>[-<unique>][-<suffix>]

var functionAppName = joinName([cp, abbr.functionApp, workload, regionCode, instance, envToken, uFunc, suffix], sep)
var appServicePlanName = joinName([cp, abbr.appServicePlan, workload, regionCode, instance, envToken, uPlan, suffix], sep)
var appInsightsName = joinName([cp, abbr.appInsights, workload, regionCode, instance, envToken, uInsights, suffix], sep)
var logAnalyticsWorkspaceName = joinName([cp, abbr.logAnalytics, workload, regionCode, instance, envToken, uLog, suffix], sep)

// Key Vault (<=24 chars, dashed). Storage (<=24 chars, no dashes, no region token; instance token
// only for instances other than 01, see instanceToken).
var botStorageAccountName = storageName([cp, abbr.storageAccount, shortWorkload, instanceToken, envToken, uStorage, suffix])

// A custom environment token longer than one letter can push the Key Vault name past 24 characters,
// where truncation would cut the environment off. Such names drop the workload token instead, so
// the environment and instance survive. Single-letter environments (every deployment before
// custom environments existed) keep the full form, truncated as before.
var keyVaultNameFull = joinName([cp, abbr.keyVault, shortWorkload, regionCode, instance, envToken, uKeyVault, suffix], sep)
var keyVaultNameCompact = joinName([cp, abbr.keyVault, regionCode, instance, envToken, uKeyVault, suffix], sep)
var keyVaultName = take(length(envToken) > 1 && length(keyVaultNameFull) > 24 ? keyVaultNameCompact : keyVaultNameFull, 24)

// Event Grid System Topic + optional dedicated distribution identity — folded into the single
// stack below (used to be a separate Automation resource group).
var eventGridSystemTopicName = joinName([cp, abbr.eventGridSystemTopic, workload, regionCode, instance, envToken, suffix], sep)
var userAssignedIdentityName = joinName([cp, abbr.userAssignedIdentity, workload, regionCode, instance, envToken, suffix], sep)

// Enterprise mode's identity for the Function App itself. Carries an extra 'app' token so it can
// never collide with the optional distribution identity above — the two are unrelated and a
// deployment may well have both.
var functionAppIdentityName = joinName([cp, abbr.userAssignedIdentity, workload, 'app', regionCode, instance, envToken, suffix], sep)

// Enterprise mode only: the NSG and route table attached to a private endpoint subnet the
// deployment creates (they live in the VNet's resource group). The 'pe' token says what they
// belong to. Abbreviations fall back for naming.settings.json files written before these existed.
var privateEndpointNsgName = joinName([cp, abbr.?networkSecurityGroup ?? 'nsg', workload, 'pe', regionCode, instance, envToken, suffix], sep)
var privateEndpointRouteTableName = joinName([cp, abbr.?routeTable ?? 'rt', workload, 'pe', regionCode, instance, envToken, suffix], sep)

var botResourceNames = {
  functionAppName: functionAppName
  appServicePlanName: appServicePlanName
  storageAccountName: botStorageAccountName
  keyVaultName: keyVaultName
  appInsightsName: appInsightsName
  logAnalyticsWorkspaceName: logAnalyticsWorkspaceName
  distributionRegistryTableName: settings.fixedNames.targetRegistryTableName
  entraCredentialRegistryTableName: settings.fixedNames.entraCredentialRegistryTableName
  eventGridSystemTopicName: eventGridSystemTopicName
  eventGridSubscriptionName: settings.fixedNames.eventGridSubscriptionName
  userAssignedIdentityName: userAssignedIdentityName
  functionAppIdentityName: functionAppIdentityName
  privateEndpointNsgName: privateEndpointNsgName
  privateEndpointRouteTableName: privateEndpointRouteTableName
}

// -- Resource group name -------------------------------------------------------
// Exception to the standard pattern: <cp>-rg-<purpose>[-<instance>]-<env> (no workload/region
// token; the instance token only for instances other than 01, see instanceToken).

var botResourceGroupName = joinName([cp, abbr.resourceGroup, settings.resourceGroups.bot, instanceToken, envToken, suffix], sep)

// =============================================================================
// Derived registry app settings (unchanged behaviour) — the distribution target
// registry table now lives on the same storage account as everything else.
// =============================================================================

var registryTableName = botResourceNames.distributionRegistryTableName
var registryTableServiceUri = 'https://${botResourceNames.storageAccountName}.table.${environment().suffixes.storage}'

var distributionRegistryAppSettings = [
  {
    name: 'AutoCert__Distribution__Registry__TableServiceUri'
    value: registryTableServiceUri
  }
  {
    name: 'AutoCert__Distribution__Registry__TableName'
    value: registryTableName
  }
]

// The Entra credential registry (and the directory-snapshot table it shares its connection
// settings with, see EntraCredentialRegistryOptions) also lives on the same storage account —
// same pattern as the distribution registry above. Without this, AddEntraCredentials's
// TableClient factories throw "Entra credential registry is not configured" on first use,
// failing every Entra HTTP endpoint with a 500.
var entraRegistryTableName = botResourceNames.entraCredentialRegistryTableName
var entraRegistryAppSettings = [
  {
    name: 'AutoCert__Entra__Registry__TableServiceUri'
    value: registryTableServiceUri
  }
  {
    name: 'AutoCert__Entra__Registry__TableName'
    value: entraRegistryTableName
  }
]

var mergedBotAppSettings = concat(botAdditionalAppSettings, distributionRegistryAppSettings, entraRegistryAppSettings)

// =============================================================================
// Independent placement resolution (Hub-and-Spoke readiness).
//
// Each of the four pieces this deployment can create resolves its own
// {resourceGroup, subscriptionId, createResourceGroup}, falling back to the single shared
// botResourceGroupName / this deployment's own subscription / the top-level createResourceGroups
// flag — so leaving `placement` entirely empty (its default) reproduces today's single-resource-
// group behaviour exactly. Storage and compute are always newly created by this deployment, so
// placement always applies to them; Key Vault/Log Analytics only consult placement when this
// deployment actually creates that resource (keyVault.createNew / monitoring.createNew) — a
// referenced EXISTING vault or workspace already fully determines its own location.
// =============================================================================

var createKeyVaultResource = keyVault.createNew
var createLogAnalyticsWorkspaceResource = monitoring.createNew

var computeResourceGroup = empty(placement.compute.resourceGroup) ? botResourceGroupName : placement.compute.resourceGroup
var computeSubscriptionId = empty(placement.compute.?subscriptionId ?? '') ? subscription().subscriptionId : placement.compute.?subscriptionId ?? ''
var computeCreateResourceGroup = placement.compute.?createResourceGroup ?? createResourceGroups

var storageResourceGroup = empty(placement.storage.resourceGroup) ? botResourceGroupName : placement.storage.resourceGroup
var storageSubscriptionId = empty(placement.storage.?subscriptionId ?? '') ? subscription().subscriptionId : placement.storage.?subscriptionId ?? ''
var storageCreateResourceGroup = placement.storage.?createResourceGroup ?? createResourceGroups

var keyVaultPlacementResourceGroup = empty(placement.keyVault.resourceGroup) ? botResourceGroupName : placement.keyVault.resourceGroup
var keyVaultPlacementSubscriptionId = empty(placement.keyVault.?subscriptionId ?? '') ? subscription().subscriptionId : placement.keyVault.?subscriptionId ?? ''
var keyVaultPlacementCreateResourceGroup = placement.keyVault.?createResourceGroup ?? createResourceGroups

var logAnalyticsPlacementResourceGroup = empty(placement.logAnalytics.resourceGroup) ? botResourceGroupName : placement.logAnalytics.resourceGroup
var logAnalyticsPlacementSubscriptionId = empty(placement.logAnalytics.?subscriptionId ?? '') ? subscription().subscriptionId : placement.logAnalytics.?subscriptionId ?? ''
var logAnalyticsPlacementCreateResourceGroup = placement.logAnalytics.?createResourceGroup ?? createResourceGroups

// Key Vault: unify the "just-resolved-a-new-vault's-would-be-id" and "existing vault" cases into
// one resourceId, exactly the pattern Deployment/infrastructure/bot/azuredeploy.bicep used before this split (and
// still uses for every other cross-resource-group reference).
var existingKeyVaultSpec = keyVault.?existing
var existingKeyVaultResourceId = createKeyVaultResource ? '' : resourceId(
  empty(existingKeyVaultSpec.?subscriptionId ?? '') ? subscription().subscriptionId : existingKeyVaultSpec.?subscriptionId ?? '',
  existingKeyVaultSpec.?resourceGroup ?? '',
  'Microsoft.KeyVault/vaults',
  existingKeyVaultSpec.?name ?? ''
)
var newKeyVaultResourceId = createKeyVaultResource
  ? resourceId(keyVaultPlacementSubscriptionId, keyVaultPlacementResourceGroup, 'Microsoft.KeyVault/vaults', botResourceNames.keyVaultName)
  : ''
var keyVaultResourceId = createKeyVaultResource ? newKeyVaultResourceId : existingKeyVaultResourceId

// Log Analytics: same unify-new-and-existing pattern as Key Vault above.
var existingLogAnalyticsWorkspaceResourceId = monitoring.?existingWorkspaceResourceId ?? ''
var newLogAnalyticsWorkspaceResourceId = createLogAnalyticsWorkspaceResource
  ? resourceId(logAnalyticsPlacementSubscriptionId, logAnalyticsPlacementResourceGroup, 'Microsoft.OperationalInsights/workspaces', botResourceNames.logAnalyticsWorkspaceName)
  : ''
var logAnalyticsWorkspaceResourceId = createLogAnalyticsWorkspaceResource ? newLogAnalyticsWorkspaceResourceId : existingLogAnalyticsWorkspaceResourceId

// Storage is always newly created by this deployment — no existing/createNew toggle.
var storageAccountResourceId = resourceId(storageSubscriptionId, storageResourceGroup, 'Microsoft.Storage/storageAccounts', botResourceNames.storageAccountName)

var storageAccountTags = botTagsByResource[?'Microsoft.Storage/storageAccounts'] ?? {}
var keyVaultResourceTags = botTagsByResource[?'Microsoft.KeyVault/vaults'] ?? {}
var logAnalyticsWorkspaceTags = botTagsByResource[?'Microsoft.OperationalInsights/workspaces'] ?? {}

// =============================================================================
// Resource groups
//
// Deduplicated by "subscriptionId::resourceGroup" so two (or more) components resolving to the
// same target resource group are never declared twice — ARM rejects a template that defines the
// same resource (by resourceId) more than once, which would otherwise happen every time placement
// is left at its all-empty default (all four components collapse onto the one shared
// botResourceGroupName). Object keys naturally dedupe on union(), which is what this relies on —
// reduce() folds the candidate list into one object keyed by that string, so a later candidate
// sharing an earlier one's key simply overwrites it. If two components pointed at the same
// resource group with CONFLICTING createResourceGroup values, whichever is processed last (order:
// compute, storage, keyVault, logAnalytics) wins — a misconfiguration either way, since a shared
// resource group either needs creating or doesn't regardless of which component asked first.
// =============================================================================

var resourceGroupCandidates = concat(
  [
    { subscriptionId: computeSubscriptionId, resourceGroup: computeResourceGroup, createResourceGroup: computeCreateResourceGroup }
    { subscriptionId: storageSubscriptionId, resourceGroup: storageResourceGroup, createResourceGroup: storageCreateResourceGroup }
  ],
  createKeyVaultResource ? [
    { subscriptionId: keyVaultPlacementSubscriptionId, resourceGroup: keyVaultPlacementResourceGroup, createResourceGroup: keyVaultPlacementCreateResourceGroup }
  ] : [],
  createLogAnalyticsWorkspaceResource ? [
    { subscriptionId: logAnalyticsPlacementSubscriptionId, resourceGroup: logAnalyticsPlacementResourceGroup, createResourceGroup: logAnalyticsPlacementCreateResourceGroup }
  ] : []
)

var resourceGroupMap = reduce(resourceGroupCandidates, {}, (acc, item) => union(acc, {
  '${item.subscriptionId}::${item.resourceGroup}': item
}))

var resourceGroupsToEnsure = items(resourceGroupMap)

// Cross-subscription-safe even for the default (single, current-subscription) case: a module
// deployed with `scope: subscription(subscriptionId)` works identically whether that subscription
// is this deployment's own or a different one, so there's exactly one code path here rather than
// an inline top-level resource for "here" plus a module for "elsewhere".
module placementResourceGroups 'modules/resource_group.bicep' = [
  for entry in resourceGroupsToEnsure: if (entry.value.createResourceGroup) {
    name: 'deploy-rg-${uniqueString(entry.value.subscriptionId, entry.value.resourceGroup)}'
    scope: subscription(entry.value.subscriptionId)
    params: {
      name: entry.value.resourceGroup
      location: location
      tags: resourceGroupTags
    }
  }
]

// =============================================================================
// Storage stack — always deployed; placement.storage decides where.
// =============================================================================

module storageStack 'bot/storage.bicep' = {
  name: 'deploy-storage-stack'
  scope: resourceGroup(storageSubscriptionId, storageResourceGroup)
  params: {
    location: location
    storageAccountName: botResourceNames.storageAccountName
    functionAppName: botResourceNames.functionAppName
    registryTableName: botResourceNames.distributionRegistryTableName
    tags: storageAccountTags
    isEnterprise: enterprise.enabled
    storageSkuName: enterprise.enabled ? enterprise.dataProtection.storageSku : 'Standard_LRS'
    softDeleteRetentionInDays: enterprise.dataProtection.softDeleteRetentionInDays
    deployEventGridQueueBridge: enableEventGridBridge && enterprise.enabled
  }
  dependsOn: [
    placementResourceGroups
  ]
}

// =============================================================================
// Key Vault stack — deployed only when creating a NEW vault; placement.keyVault decides where.
// Referencing an EXISTING vault needs no module at all — keyVaultResourceId above already points
// straight at it.
// =============================================================================

module keyVaultStack 'bot/keyvault.bicep' = if (createKeyVaultResource) {
  name: 'deploy-keyvault-stack'
  scope: resourceGroup(keyVaultPlacementSubscriptionId, keyVaultPlacementResourceGroup)
  params: {
    location: location
    keyVaultName: botResourceNames.keyVaultName
    tags: keyVaultResourceTags
    isEnterprise: enterprise.enabled
    keyVaultSkuName: enterprise.enabled ? enterprise.dataProtection.keyVaultSku : keyVaultSkuName
    softDeleteRetentionInDays: enterprise.dataProtection.softDeleteRetentionInDays
    enablePurgeProtection: enterprise.dataProtection.enablePurgeProtection
  }
  dependsOn: [
    placementResourceGroups
  ]
}

// =============================================================================
// Monitoring stack — deployed only when creating a NEW workspace; placement.logAnalytics decides
// where. Referencing an EXISTING workspace (standard mode's monitoring.existingWorkspaceResourceId,
// or Enterprise mode's mandatory enterprise.monitoring.logAnalyticsWorkspaceResourceId) needs no
// module at all — logAnalyticsWorkspaceResourceId above already points straight at it.
// =============================================================================

module monitoringStack 'bot/monitoring.bicep' = if (createLogAnalyticsWorkspaceResource) {
  name: 'deploy-monitoring-stack'
  scope: resourceGroup(logAnalyticsPlacementSubscriptionId, logAnalyticsPlacementResourceGroup)
  params: {
    location: location
    workspaceName: botResourceNames.logAnalyticsWorkspaceName
    tags: logAnalyticsWorkspaceTags
  }
  dependsOn: [
    placementResourceGroups
  ]
}

// =============================================================================
// Bot stack — Function App, App Service Plan, App Insights, Event Grid bridge, and optional
// dedicated distribution identity. placement.compute decides where; storage/Key Vault/Log
// Analytics are consumed as resolved resource IDs, cross-scoped internally wherever they land.
// =============================================================================

module bot 'bot/azuredeploy.bicep' = {
  name: 'deploy-bot-stack'
  scope: resourceGroup(computeSubscriptionId, computeResourceGroup)
  params: {
    location: location
    resourceNames: botResourceNames
    managedIdentity: managedIdentity
    storageAccountResourceId: storageAccountResourceId
    keyVaultResourceId: keyVaultResourceId
    logAnalyticsWorkspaceResourceId: logAnalyticsWorkspaceResourceId
    tagsByResource: botTagsByResource
    appPackageUri: appPackageUri
    channel: channel
    additionalAppSettings: mergedBotAppSettings
    dnsZones: dnsZones
    managedKeyVaults: managedKeyVaults
    appServiceSites: appServiceSites
    frontDoorProfiles: frontDoorProfiles
    applicationGateways: applicationGateways
    apiManagementServices: apiManagementServices
    containerApps: containerApps
    aksClusters: aksClusters
    arcMachines: arcMachines
    virtualMachines: virtualMachines
    releaseStorageAccountResourceId: releaseStorageAccountResourceId
    enableEventGridBridge: enableEventGridBridge
    eventGridTargetFunctionName: eventGridTargetFunctionName
    deployDistributionUserAssignedIdentity: deployDistributionUserAssignedIdentity
    entraReaderAppTenantId: entraReaderAppTenantId
    entraReaderAppApplicationId: entraReaderAppApplicationId
    entraReaderAppClientSecret: entraReaderAppClientSecret
    entraSubTenantAppTenantId: entraSubTenantAppTenantId
    entraSubTenantAppApplicationId: entraSubTenantAppApplicationId
    entraSubTenantAppDisplayName: entraSubTenantAppDisplayName
    entraSubTenantAppClientSecret: entraSubTenantAppClientSecret
    enterprise: enterprise
    authentication: authentication
    hostingPlan: hostingPlan
  }
  // Compute reads storage/Key Vault/Log Analytics via cross-resource-group `existing` references
  // and RBAC grants (see azuredeploy.bicep), none of which imply an automatic dependency the way a
  // same-file resource reference would — these dependsOn entries are what actually guarantees
  // those stacks (and their resource groups) exist before compute starts. Harmless no-ops for
  // whichever of keyVaultStack/monitoringStack didn't deploy (Bicep treats a dependsOn on a
  // condition-false module as already satisfied).
  dependsOn: [
    placementResourceGroups
    storageStack
    keyVaultStack
    monitoringStack
  ]
}

// =============================================================================
// Outputs
// =============================================================================

output botResourceGroupName string = botResourceGroupName
output enterpriseEnabled bool = bot.outputs.enterpriseEnabled
output easyAuthConfigured bool = bot.outputs.easyAuthConfigured
output diagnosticsConfigured bool = bot.outputs.diagnosticsConfigured
output alertsActionGroupResourceId string = bot.outputs.alertsActionGroupResourceId

output functionAppName string = bot.outputs.functionAppName
output functionAppResourceId string = bot.outputs.functionAppResourceId
output functionAppDefaultHostName string = bot.outputs.functionAppDefaultHostName
output functionAppPrincipalId string = bot.outputs.principalId
output functionAppIdentityResourceId string = bot.outputs.functionAppIdentityResourceId
output functionAppIdentityClientId string = bot.outputs.functionAppIdentityClientId
output keyVaultName string = bot.outputs.keyVaultName
output keyVaultResourceId string = bot.outputs.keyVaultResourceId
output keyVaultBaseUrl string = bot.outputs.keyVaultBaseUrl

output registryStorageAccountResourceId string = bot.outputs.storageAccountResourceId
output registryTableName string = bot.outputs.registryTableName
output registryTableUri string = bot.outputs.registryTableUri
output eventGridBridgeEnabled bool = bot.outputs.eventGridBridgeEnabled
output eventGridBridgeDeliveryMode string = bot.outputs.eventGridBridgeDeliveryMode
output eventGridSystemTopicResourceId string = bot.outputs.eventGridSystemTopicResourceId
output distributionUserAssignedIdentityResourceId string = bot.outputs.distributionUserAssignedIdentityResourceId
output distributionUserAssignedIdentityClientId string = bot.outputs.distributionUserAssignedIdentityClientId
output distributionUserAssignedIdentityPrincipalId string = bot.outputs.distributionUserAssignedIdentityPrincipalId

// Per-component resource-group/subscription outputs — where each piece actually landed. Equal to
// botResourceGroupName / this subscription for every component whenever `placement` is left at
// its all-empty default.
output computeResourceGroupName string = computeResourceGroup
output computeResourceGroupSubscriptionId string = computeSubscriptionId
output storageResourceGroupName string = storageResourceGroup
output storageResourceGroupSubscriptionId string = storageSubscriptionId
output keyVaultResourceGroupName string = createKeyVaultResource ? keyVaultPlacementResourceGroup : (existingKeyVaultSpec.?resourceGroup ?? '')
output keyVaultResourceGroupSubscriptionId string = createKeyVaultResource
  ? keyVaultPlacementSubscriptionId
  : (empty(existingKeyVaultSpec.?subscriptionId ?? '') ? subscription().subscriptionId : existingKeyVaultSpec.?subscriptionId ?? '')
output logAnalyticsResourceGroupName string = createLogAnalyticsWorkspaceResource ? logAnalyticsPlacementResourceGroup : ''
output logAnalyticsResourceGroupSubscriptionId string = createLogAnalyticsWorkspaceResource ? logAnalyticsPlacementSubscriptionId : ''

// Handy for `az deployment sub what-if` — inspect the derived names before deploy.
output derivedBotResourceNames object = botResourceNames
