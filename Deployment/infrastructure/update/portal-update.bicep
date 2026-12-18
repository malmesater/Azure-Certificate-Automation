targetScope = 'resourceGroup'

// =============================================================================
// Entry point for the portal's "Update from GitHub" button (Deployment/docs/getting-started/
// deployment-setup.md), paired with ../uiFormDefinition.update.json. Replaces the code of an
// existing AutoCert Function App with a GitHub Release package through ARM's "onedeploy"
// extension — the same thing Deployment/Update.ps1 does — and nothing else: no app setting, no
// other resource is declared, so settings made in the web UI are untouched. That is the difference
// from re-running a "Deploy to Azure" button, which redeclares the Function App's whole
// app-settings list.
//
// azuredeploy.bicep next to this file is what Update.ps1 uses; its defaults come from the settings
// files, which the portal cannot evaluate, hence this separate, self-contained template.
// =============================================================================

@description('Name of the existing AutoCert Function App to update, in this resource group.')
param functionAppName string

@description('URL of the release package. The form passes the latest GitHub Release, or the release of the version entered.')
param appPackageUri string

resource functionApp 'Microsoft.Web/sites@2025-03-01' existing = {
  name: functionAppName
}

resource functionAppDeploy 'Microsoft.Web/sites/extensions@2025-03-01' = {
  parent: functionApp
  name: 'onedeploy'
  #disable-next-line BCP187
  properties: {
    packageUri: appPackageUri
    type: 'zip'
  }
}

output functionAppName string = functionApp.name
output appPackageUri string = appPackageUri
