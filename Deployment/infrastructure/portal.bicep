targetScope = 'subscription'

// =============================================================================
// Entry point for the portal's "Deploy to Azure" buttons (README.md), paired with
// uiFormDefinition.json (standard) and uiFormDefinition.enterprise.json (Enterprise mode). It exists
// only to give the portal a template whose parameters it can handle: main.bicep's defaults come from
// the settings files (loadJsonContent), which Bicep emits as variable references, and the portal
// cannot evaluate those — it then treats every such parameter as required and refuses the form.
// This template takes just what the forms ask for and passes it on; everything else keeps
// main.bicep's defaults, i.e. the settings templates.
//
// Deploy.ps1 never uses this file; it deploys main.bicep directly.
// =============================================================================

@description('Azure region for the resource group and all deployed resources.')
param location string

@description('Overrides for the naming settings — customerPrefix, regionCode (\'auto\' derives it from location), instance, environment. See main.bicep.')
param namingOverrides object = {}

@description('URL of the release package to deploy. The form passes the latest GitHub Release.')
param appPackageUri string = ''

@description('Release channel the deployment tracks.')
@allowed([
  'stable'
  'preview'
])
param channel string = 'stable'

@description('Tags applied to the resource groups.')
param resourceGroupTags object = {}

@description('Enterprise mode settings, in the shape of enterprise.settings.json\'s enterprise object — sent by uiFormDefinition.enterprise.json with enabled true. Empty (the default, and what the standard form sends) deploys the standard topology. authentication.tenantId left empty means this subscription\'s tenant. See docs/setup/enterprise/README.md.')
param enterprise object = {}

// What Deploy.ps1 -Enterprise does in PowerShell before it calls main.bicep, done here instead:
// switch Enterprise mode on, and attach monitoring to the chosen workspace (createNew false).
var enterpriseDefaults = loadJsonContent('../settings/enterprise.settings.json').enterprise
var enterpriseEnabled = enterprise.?enabled ?? false
var enterpriseAuthentication = union(enterpriseDefaults.authentication, enterprise.?authentication ?? {})
var effectiveEnterprise = enterpriseEnabled
  ? union(enterpriseDefaults, enterprise, {
      authentication: union(enterpriseAuthentication, {
        tenantId: empty(enterpriseAuthentication.tenantId) ? tenant().tenantId : enterpriseAuthentication.tenantId
      })
    })
  : enterpriseDefaults
var enterpriseWorkspaceId = enterpriseEnabled ? (enterprise.?monitoring.?logAnalyticsWorkspaceResourceId ?? '') : ''
var defaultMonitoring = loadJsonContent('../settings/default.settings.json').monitoring

module autocert 'main.bicep' = {
  name: 'autocert-${uniqueString(deployment().name)}'
  params: {
    location: location
    namingOverrides: namingOverrides
    appPackageUri: appPackageUri
    channel: channel
    resourceGroupTags: resourceGroupTags
    enterprise: effectiveEnterprise
    monitoring: empty(enterpriseWorkspaceId)
      ? defaultMonitoring
      : {
          createNew: false
          existingWorkspaceResourceId: enterpriseWorkspaceId
        }
  }
}

output functionAppName string = autocert.outputs.functionAppName
output functionAppDefaultHostName string = autocert.outputs.functionAppDefaultHostName
output botResourceGroupName string = autocert.outputs.botResourceGroupName
output keyVaultName string = autocert.outputs.keyVaultName
output enterpriseEnabled bool = autocert.outputs.enterpriseEnabled
