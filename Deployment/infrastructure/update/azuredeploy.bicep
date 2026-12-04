targetScope = 'resourceGroup'

// =============================================================================
// Redeploys a specific (or the latest) AutoCert build onto an existing
// Function App, with no local build required. Packages are built once by
// Development/Release.ps1 and uploaded to a shared release storage account (see
// Deployment/settings/release.settings.json's release section); the package is
// deployed via the Function App's "onedeploy" extension from a short-lived
// read-only SAS URL — passed in by Deployment/Update.ps1, or generated here when
// the template is deployed on its own.
// =============================================================================

@description('Name of the existing AutoCert Function App to update.')
@minLength(1)
param functionAppName string

@description('AutoCert version to deploy, as published by Development/Release.ps1. Use "latest" or a specific version such as 1.0.0 or v1.0.0. Defaults to Deployment/settings/release.settings.json release.defaultVersion.')
@minLength(1)
param targetVersion string = loadJsonContent('../../settings/release.settings.json').release.defaultVersion

@description('Resource group containing the release storage account. Defaults to Deployment/settings/release.settings.json release.resourceGroup.')
param releaseResourceGroup string = loadJsonContent('../../settings/release.settings.json').release.resourceGroup

@description('Name of the storage account holding versioned release packages. Defaults to Deployment/settings/release.settings.json release.storageAccountName.')
param releaseStorageAccountName string = loadJsonContent('../../settings/release.settings.json').release.storageAccountName

@description('Blob container holding release packages. Defaults to Deployment/settings/release.settings.json release.containerName.')
param releaseContainerName string = loadJsonContent('../../settings/release.settings.json').release.containerName

@description('Subscription ID containing the release storage account, if different from the subscription this Function App is being updated in. Defaults to Deployment/settings/release.settings.json release.subscriptionId; leave both empty to use this deployment\'s own subscription.')
param releaseSubscriptionId string = loadJsonContent('../../settings/release.settings.json').release.?subscriptionId ?? ''

@description('Expiry of the generated SAS token used to fetch the package. Do not set manually — it always defaults to one hour from now, which is more than enough time for the deployment to pull the package.')
param sasTokenExpiry string = dateTimeAdd(utcNow(), 'PT1H')

@description('Ready-to-use package URL (including its SAS token). Deployment/Update.ps1 passes one signed with the caller\'s own identity (a user delegation SAS), which works on a release storage account with shared-key access disabled. Leave empty to have this template sign an account SAS itself, which needs shared-key access on the account.')
@secure()
param appPackageUri string = ''

var versionIsLatest = toLower(targetVersion) == 'latest'
var normalizedVersion = startsWith(toLower(targetVersion), 'v')
  ? substring(targetVersion, 1, length(targetVersion) - 1)
  : targetVersion
var blobName = versionIsLatest ? 'autocert-latest.zip' : 'autocert-v${normalizedVersion}.zip'
var effectiveReleaseSubscriptionId = empty(releaseSubscriptionId) ? subscription().subscriptionId : releaseSubscriptionId

resource releaseStorageAccount 'Microsoft.Storage/storageAccounts@2025-06-01' existing = {
  name: releaseStorageAccountName
  scope: resourceGroup(effectiveReleaseSubscriptionId, releaseResourceGroup)
}

var accountSasProperties = {
  signedServices: 'b'
  signedResourceTypes: 'o'
  signedPermission: 'r'
  signedExpiry: sasTokenExpiry
  signedProtocol: 'https'
}

// ARM evaluates only the branch if() picks, so listAccountSas — and the shared-key access it needs —
// is only touched when no ready-made URL was passed in.
var effectiveAppPackageUri = !empty(appPackageUri)
  ? appPackageUri
  : '${releaseStorageAccount.properties.primaryEndpoints.blob}${releaseContainerName}/${blobName}?${releaseStorageAccount.listAccountSas('2025-06-01', accountSasProperties).accountSasToken}'

resource functionApp 'Microsoft.Web/sites@2025-03-01' existing = {
  name: functionAppName
}

resource functionAppDeploy 'Microsoft.Web/sites/extensions@2025-03-01' = {
  parent: functionApp
  name: 'onedeploy'
  #disable-next-line BCP187
  properties: {
    packageUri: effectiveAppPackageUri
    type: 'zip'
  }
}

output functionAppName string = functionApp.name
output targetVersion string = targetVersion
output blobName string = blobName
