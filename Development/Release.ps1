<#
.SYNOPSIS
  Builds a versioned release of AutoCert and uploads it to a shared Azure
  Blob Storage account, so deploying or updating a Function App never needs a
  local rebuild again — see Deployment/infrastructure/update/azuredeploy.bicep and Deployment/Deploy.ps1.

.DESCRIPTION
  Packages are published to private Azure Blob Storage rather than GitHub
  Releases, because this repository is private and Bicep's "onedeploy"
  packageUri mechanism can only fetch from a plain, unauthenticated URL — a
  private GitHub Release asset URL requires an Authorization header it can't
  send. A SAS-token URL on a blob is exactly that: a plain URL with the
  authorization embedded in the query string.

  1. npm install / build the ClientApp (setup + certificates web UI) into wwwroot
  2. dotnet build / test / publish the Function App
  3. Zip the publish output
  4. Ensure the release resource group / storage account / container exist
     (idempotent — safe to run every time)
  5. Upload the zip as both a version-pinned blob (autocert-vX.Y.Z.zip)
     and the "latest" alias (autocert-latest.zip), stamping a "version"
     metadata key on each so a deployed bot can check the "latest" blob's
     metadata to detect when a newer release is available (see
     Services/UpdateCheckService.cs)

  Storage account/resource group/container names default to the release
  section of Deployment/settings/release.settings.json. storageAccountName must be
  globally unique across Azure — if creation fails because the name is taken,
  edit Deployment/settings/release.settings.json (or pass -ReleaseStorageAccountName)
  and re-run.

  This script only ever touches the release storage account, so it switches
  the Azure CLI's active subscription to Deployment/settings/release.settings.json's
  release.subscriptionId if set, falling back to Deployment/settings/default.settings.json's
  top-level subscriptionId,
  so releases always land in the intended subscription regardless of your
  current `az login` context — even if release storage lives in a different
  subscription than any given bot deployment (e.g. one shared "releases"
  subscription serving multiple per-customer bot subscriptions).

.PARAMETER Version
  Release version, e.g. "1.0.0" or "v1.0.0" (the "v" prefix is added
  automatically if missing).

.PARAMETER Channel
  Which release channel to publish to: "preview" or "stable". Defaults to
  Deployment/settings/release.settings.json's release.defaultChannel (normally
  "preview" — see that file's comment for why). Publishing to "stable" is a
  deliberate action, normally taken once per sprint after that sprint's
  preview builds have been validated; it never happens implicitly.

.PARAMETER Location
  Azure region for the release storage account (only used the first time it is
  created). Defaults to swedencentral.

.PARAMETER ReleaseSubscriptionId
  Subscription to publish the release into. Defaults to
  Deployment/settings/release.settings.json's release.subscriptionId, falling back
  to Deployment/settings/default.settings.json's top-level subscriptionId,
  falling back to whatever's currently active in `az login`.

.PARAMETER SkipTests
  Skip `dotnet test` before publishing.

.EXAMPLE
  .\Development\Release.ps1 -Version 1.0.0

.EXAMPLE
  .\Development\Release.ps1 -Version 2.17.0 -Channel stable
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$Version,
    [ValidateSet('stable', 'preview')]
    [string]$Channel,
    [string]$Location = 'swedencentral',
    [string]$ReleaseResourceGroup,
    [string]$ReleaseStorageAccountName,
    [string]$ReleaseContainerName,
    [string]$ReleaseSubscriptionId,
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'

# Prevents a well-known false failure: with node reuse (the dotnet CLI's default), the MSBuild
# worker process from `dotnet build` below can still be holding a lock on a project's output DLL
# (e.g. AutoCert.Distribution.dll) when `dotnet test` immediately rebuilds the same
# project a few seconds later, causing an intermittent MSB3027/MSB3021 "file is locked by .NET
# Host" copy failure. Disabling node reuse for this script's process (and everything it spawns)
# makes build/test/publish run back-to-back reliably at the cost of a slightly slower build.
$env:MSBUILDDISABLENODEREUSE = '1'

$normalizedVersion = $Version
if ($normalizedVersion.StartsWith('v')) {
    $normalizedVersion = $normalizedVersion.Substring(1)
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

# Release.ps1 lives directly under Development/, alongside the solution and src/ it builds — no
# need to go up a level first (unlike -settings above, which lives in the sibling Deployment/ folder).
$solution = Join-Path $PSScriptRoot 'AutoCert.slnx'
$appProject = Join-Path $PSScriptRoot 'src\AutoCert.App\AutoCert.App.csproj'
$clientAppDir = Join-Path $PSScriptRoot 'src\AutoCert.App\ClientApp'
$publishDir = Join-Path $PSScriptRoot '.release-publish'
# Built zips go to Deployment/releases, next to Deploy.ps1/Update.ps1/Upgrade.ps1 that ship them,
# rather than inside the source tree.
$releasesDir = Join-Path (Split-Path -Parent $PSScriptRoot) 'Deployment/releases'
$zipPath = Join-Path $releasesDir "autocert-v$normalizedVersion.zip"
$versionBlobName = "autocert-v$normalizedVersion.zip"
$latestBlobName = 'autocert-latest.zip'

# -----------------------------------------------------------------------------
# 1. Build the web UI (setup + certificates pages) into wwwroot
# -----------------------------------------------------------------------------

Write-Host '==> npm install (ClientApp)' -ForegroundColor Cyan
Push-Location $clientAppDir
try {
    npm install
    if ($LASTEXITCODE -ne 0) { throw 'npm install failed.' }

    Write-Host '==> npm run build (ClientApp)' -ForegroundColor Cyan
    npm run build
    if ($LASTEXITCODE -ne 0) { throw 'npm run build failed.' }
}
finally {
    Pop-Location
}

# -----------------------------------------------------------------------------
# 2. Build, test, publish
# -----------------------------------------------------------------------------

Write-Host '==> dotnet build' -ForegroundColor Cyan
dotnet build $solution -c Release
if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed.' }

if (-not $SkipTests) {
    Write-Host '==> dotnet test' -ForegroundColor Cyan
    dotnet test $solution -c Release
    if ($LASTEXITCODE -ne 0) { throw 'dotnet test failed.' }
}

Write-Host '==> dotnet publish' -ForegroundColor Cyan
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
dotnet publish $appProject -c Release -o $publishDir
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

# -----------------------------------------------------------------------------
# 3. Package
# -----------------------------------------------------------------------------

Write-Host '==> Packaging zip' -ForegroundColor Cyan
if (-not (Test-Path $releasesDir)) { New-Item -ItemType Directory -Path $releasesDir | Out-Null }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zipPath

# -----------------------------------------------------------------------------
# 4. Ensure the release storage account exists (idempotent)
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
# 5. Upload the version-pinned blob and update the "latest" alias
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

Write-Host ''
Write-Host "Released v$normalizedVersion to the '$Channel' channel ($ReleaseStorageAccountName/$ReleaseContainerName)." -ForegroundColor Green
Write-Host 'Deploy or update a Function App with it:' -ForegroundColor Green
Write-Host "  .\Deployment\Deploy.ps1 -Version $normalizedVersion -Channel $Channel" -ForegroundColor Green
Write-Host '  or' -ForegroundColor Green
Write-Host "  .\Deployment\Update.ps1 -Version $normalizedVersion -Channel $Channel" -ForegroundColor Green
