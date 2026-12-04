<#
.SYNOPSIS
  Uploads an already-built release zip from Deployment/releases to the shared
  release storage account, without rebuilding anything — the upload-only half
  of Development/Release.ps1's steps 4-5.

.DESCRIPTION
  Development/Release.ps1 builds the app (npm + dotnet), zips it into Deployment/releases,
  then ensures the release storage account exists and uploads the zip. This
  script skips straight to that last part: it expects
  Deployment/releases/autocert-vX.Y.Z.zip to already exist locally (e.g. you
  ran Release.ps1 once already, or copied a zip in from elsewhere) and just
  pushes it to Azure Blob Storage as both the version-pinned blob
  (autocert-vX.Y.Z.zip) and the "latest" alias
  (autocert-latest.zip), stamping a "version" metadata key on each —
  see Development/Release.ps1's header comment for why blob storage (not GitHub
  Releases) and why the metadata key exists.

  Storage account/resource group/container names default to the release
  section of Deployment/settings/release.settings.json, same as Release.ps1.

.PARAMETER Version
  Release version to upload, e.g. "1.0.0" or "v1.0.0" (the "v" prefix is added
  automatically if missing). Must match an existing
  Deployment/releases/autocert-v<Version>.zip file.

.PARAMETER Channel
  Which release channel to upload to: "preview" or "stable". Defaults to
  Deployment/settings/release.settings.json's release.defaultChannel (normally
  "preview"). Since this script re-uploads the same local zip Release.ps1
  already built rather than rebuilding, it's the exact way to promote an
  already-validated preview build to stable byte-for-byte — e.g. after
  ".\Development\Release.ps1 -Version 2.17.0" (preview) has been validated,
  ".\Development\Upload.ps1 -Version 2.17.0 -Channel stable" ships those identical
  bits to stable without a second build.

.PARAMETER SkipLatest
  Only upload the version-pinned blob; leave the existing "latest" alias
  untouched.

.PARAMETER Location
  Azure region for the release storage account (only used the first time it
  is created). Defaults to swedencentral.

.PARAMETER ReleaseSubscriptionId
  Subscription to upload into. Defaults to
  Deployment/settings/release.settings.json's release.subscriptionId, falling
  back to Deployment/settings/default.settings.json's top-level
  subscriptionId, falling back to whatever's currently active in `az login`.

.EXAMPLE
  .\Development\Upload.ps1 -Version 2.2.0

.EXAMPLE
  .\Development\Upload.ps1 -Version 2.2.0 -SkipLatest

.EXAMPLE
  .\Development\Upload.ps1 -Version 2.17.0 -Channel stable
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$Version,
    [ValidateSet('stable', 'preview')]
    [string]$Channel,
    [switch]$SkipLatest,
    [string]$Location = 'swedencentral',
    [string]$ReleaseResourceGroup,
    [string]$ReleaseStorageAccountName,
    [string]$ReleaseContainerName,
    [string]$ReleaseSubscriptionId
)

$ErrorActionPreference = 'Stop'

$normalizedVersion = $Version
if ($normalizedVersion.StartsWith('v')) {
    $normalizedVersion = $normalizedVersion.Substring(1)
}

$releasesDir = Join-Path (Split-Path -Parent $PSScriptRoot) 'Deployment/releases'
$versionBlobName = "autocert-v$normalizedVersion.zip"
$latestBlobName = 'autocert-latest.zip'
$zipPath = Join-Path $releasesDir $versionBlobName

if (-not (Test-Path $zipPath)) {
    throw "Could not find $zipPath. Run '.\Development\Release.ps1 -Version $normalizedVersion' to build it, or place a zip named '$versionBlobName' in Deployment/releases first."
}

$deploymentDir = Join-Path (Split-Path -Parent $PSScriptRoot) 'Deployment'
# The settings working copies are created from Deployment/settings/templates/ on first run.
. (Join-Path $deploymentDir 'lib/SettingsTemplates.ps1')
$createdSettings = @(Initialize-DeploymentSettings -DeploymentRoot $deploymentDir)

if ($createdSettings.Count -gt 0) {
    Stop-ForSettingsReview -CreatedFiles $createdSettings
}

$settingsDir = Join-Path $deploymentDir 'settings'
$releaseSettings = Get-Content (Join-Path $settingsDir 'release.settings.json') -Raw | ConvertFrom-Json
$botSettings = Get-Content (Join-Path $settingsDir 'default.settings.json') -Raw | ConvertFrom-Json

if (-not $Channel) { $Channel = $releaseSettings.release.defaultChannel }
if (-not $Channel) { $Channel = 'preview' }
if (-not $ReleaseResourceGroup) { $ReleaseResourceGroup = $releaseSettings.release.resourceGroup }
if (-not $ReleaseStorageAccountName) { $ReleaseStorageAccountName = $releaseSettings.release.storageAccountName }
if (-not $ReleaseResourceGroup -or -not $ReleaseStorageAccountName) {
    throw "Release storage not set. Either pass -ReleaseResourceGroup and -ReleaseStorageAccountName, or fill in resourceGroup/storageAccountName in Deployment/settings/release.settings.json."
}
if (-not $ReleaseContainerName) {
    $ReleaseContainerName = if ($Channel -eq 'preview') { $releaseSettings.release.previewContainerName } else { $releaseSettings.release.containerName }
}
if (-not $ReleaseSubscriptionId) { $ReleaseSubscriptionId = $releaseSettings.release.subscriptionId }
if (-not $ReleaseSubscriptionId) { $ReleaseSubscriptionId = $botSettings.subscriptionId }

if ($ReleaseSubscriptionId) {
    Write-Host "==> Switching active subscription to $ReleaseSubscriptionId" -ForegroundColor Cyan
    az account set --subscription $ReleaseSubscriptionId
    if ($LASTEXITCODE -ne 0) { throw "Could not switch to subscription '$ReleaseSubscriptionId' from Deployment/settings/release.settings.json." }
}

# -----------------------------------------------------------------------------
# Ensure the release storage account exists (idempotent)
# -----------------------------------------------------------------------------

Write-Host "==> Ensuring release storage account '$ReleaseStorageAccountName' exists (channel: $Channel, container: $ReleaseContainerName)" -ForegroundColor Cyan

az group create --name $ReleaseResourceGroup --location $Location --output none
if ($LASTEXITCODE -ne 0) { throw 'Could not create/verify the release resource group.' }

az storage account create `
    --name $ReleaseStorageAccountName `
    --resource-group $ReleaseResourceGroup `
    --location $Location `
    --sku Standard_LRS `
    --kind StorageV2 `
    --min-tls-version TLS1_2 `
    --allow-blob-public-access false `
    --output none
if ($LASTEXITCODE -ne 0) {
    throw "Could not create/verify the release storage account. If the name '$ReleaseStorageAccountName' is already taken by another Azure customer (storage account names are globally unique), edit release.storageAccountName in Deployment/settings/release.settings.json to something unique and re-run."
}

$storageKey = az storage account keys list --account-name $ReleaseStorageAccountName --resource-group $ReleaseResourceGroup --query '[0].value' -o tsv
if ($LASTEXITCODE -ne 0 -or -not $storageKey) { throw 'Could not retrieve the release storage account key.' }

az storage container create `
    --name $ReleaseContainerName `
    --account-name $ReleaseStorageAccountName `
    --account-key $storageKey `
    --public-access off `
    --output none
if ($LASTEXITCODE -ne 0) { throw 'Could not create/verify the release container.' }

# -----------------------------------------------------------------------------
# Upload the version-pinned blob and (unless -SkipLatest) the "latest" alias
# -----------------------------------------------------------------------------

Write-Host "==> Uploading $versionBlobName" -ForegroundColor Cyan
az storage blob upload `
    --account-name $ReleaseStorageAccountName `
    --account-key $storageKey `
    --container-name $ReleaseContainerName `
    --name $versionBlobName `
    --file $zipPath `
    --metadata "version=$normalizedVersion" `
    --overwrite `
    --output none
if ($LASTEXITCODE -ne 0) { throw 'Failed to upload the version-pinned release blob.' }

if (-not $SkipLatest) {
    Write-Host "==> Updating $latestBlobName" -ForegroundColor Cyan
    az storage blob upload `
        --account-name $ReleaseStorageAccountName `
        --account-key $storageKey `
        --container-name $ReleaseContainerName `
        --name $latestBlobName `
        --file $zipPath `
        --metadata "version=$normalizedVersion" `
        --overwrite `
        --output none
    if ($LASTEXITCODE -ne 0) { throw 'Failed to upload the latest release blob.' }
}

Write-Host ''
Write-Host "Uploaded v$normalizedVersion to the '$Channel' channel ($ReleaseStorageAccountName/$ReleaseContainerName)." -ForegroundColor Green
Write-Host 'Deploy or update a Function App with it:' -ForegroundColor Green
Write-Host "  .\Deployment\Deploy.ps1 -Version $normalizedVersion -Channel $Channel" -ForegroundColor Green
Write-Host '  or' -ForegroundColor Green
Write-Host "  .\Deployment\Update.ps1 -Version $normalizedVersion -Channel $Channel" -ForegroundColor Green
