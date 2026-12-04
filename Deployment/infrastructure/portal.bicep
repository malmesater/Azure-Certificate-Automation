targetScope = 'subscription'

// =============================================================================
// Entry point for the portal's "Deploy to Azure" button (README.md), paired with
// uiFormDefinition.json. It exists only to give the portal a template whose parameters it can
// handle: main.bicep's defaults come from the settings files (loadJsonContent), which Bicep emits
// as variable references, and the portal cannot evaluate those — it then treats every such
// parameter as required and refuses the form. This template takes just what the form asks for and
// passes it on; everything else keeps main.bicep's defaults, i.e. the settings templates.
//
// Deploy.ps1 never uses this file; it deploys main.bicep directly.
// =============================================================================

@description('Azure region for the resource group and all deployed resources.')
param location string

@description('Overrides for the naming settings — customerPrefix, regionCode, environment. See main.bicep.')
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

module autocert 'main.bicep' = {
  name: 'autocert-${uniqueString(deployment().name)}'
  params: {
    location: location
    namingOverrides: namingOverrides
    appPackageUri: appPackageUri
    channel: channel
    resourceGroupTags: resourceGroupTags
  }
}

output functionAppName string = autocert.outputs.functionAppName
output functionAppDefaultHostName string = autocert.outputs.functionAppDefaultHostName
output botResourceGroupName string = autocert.outputs.botResourceGroupName
output keyVaultName string = autocert.outputs.keyVaultName
