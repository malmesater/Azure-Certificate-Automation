<#
.SYNOPSIS
  Pushes a released AutoCert build onto an already-deployed Function App,
  without touching its app settings — safe to run against an environment that
  already has DNS provider / ACME settings configured via the Settings page.

.DESCRIPTION
  Thin wrapper around Deployment/infrastructure/update/azuredeploy.bicep. Unlike Deployment/Deploy.ps1
  (which redeploys Deployment/infrastructure/main.bicep and therefore redeclares the Function
  App's entire app-settings list), this script only touches the "onedeploy"
  extension resource — it cannot add, remove, or change a single app setting.
  Use this for routine "ship a new build" updates; reserve Deployment/Deploy.ps1
  for a fresh deployment or a deliberate infrastructure change.

  Resolves -ResourceGroup/-FunctionAppName from
  Deployment/settings/default.settings.json's "bot" section when not passed
  explicitly. If that file has a non-empty subscriptionId, this script
  switches the Azure CLI's active subscription to it first, so updates always
  land in the intended subscription regardless of your current `az login`
  context.

.PARAMETER ResourceGroup
  Resource group containing the Function App to update. Defaults to
  Deployment/settings/default.settings.json's bot.resourceGroup.

.PARAMETER FunctionAppName
  Name of the Function App to update. Defaults to
  Deployment/settings/default.settings.json's bot.functionAppName.

.PARAMETER Version
  Which release of AutoCert to deploy, as published by Development/Release.ps1.
  Defaults to Deployment/settings/release.settings.json's release.defaultVersion
  (normally "latest").

.PARAMETER Channel
  Which release channel to pull the package from: "stable" or "preview". If
  not passed, this script reads the target Function App's own
  AutoCert__Release__Channel app setting (set by Deployment/Deploy.ps1)
  and defaults to that — so updating an existing stable deployment stays on
  stable, and an existing preview deployment stays on preview, without
  needing to remember to pass -Channel every time. Only falls back to
  "stable" (matching Deployment/Deploy.ps1's own default) when the target has no
  recorded channel yet (a deployment from before Phase 35). This script never
  writes AutoCert__Release__Channel itself (it's app-settings-safe by
  design) — pass -Channel explicitly to pull from a different channel than
  the one currently recorded; the recorded channel itself only changes via
  Deployment/Deploy.ps1.

.PARAMETER ReleaseResourceGroup
  Resource group containing the release storage account. Defaults to
  Deployment/settings/release.settings.json's release.resourceGroup.

.PARAMETER ReleaseStorageAccountName
  Storage account holding versioned release packages. Defaults to
  Deployment/settings/release.settings.json's release.storageAccountName.

.PARAMETER ReleaseContainerName
  Blob container holding release packages. Defaults to
  Deployment/settings/release.settings.json's release.containerName.

.PARAMETER ReleaseSubscriptionId
  Subscription containing the release storage account, if different from the
  Function App's own subscription. Defaults to
  Deployment/settings/release.settings.json's release.subscriptionId; leave both
  empty if release storage lives in the
  same subscription as the Function App being updated.

.PARAMETER SkipReleaseStorageCheck
  Skip the check that Azure can download from the release storage account (its
  public network access and firewall). Only useful when a virtual network or
  private route you know about makes it reachable anyway.

.EXAMPLE
  .\Deployment\Update.ps1

.EXAMPLE
  .\Deployment\Update.ps1 -Version 1.0.0

.EXAMPLE
  .\Deployment\Update.ps1 -Version 2.17.0 -Channel stable

.EXAMPLE
  .\Deployment\Update.ps1 -ResourceGroup contoso-rg-bot-p -FunctionAppName contoso-func-autocert-sc-01-p
#>

[CmdletBinding()]
param(
    [string]$ResourceGroup,
    [string]$FunctionAppName,
    [string]$Version,
    [ValidateSet('stable', 'preview')]
    [string]$Channel,
    [string]$ReleaseResourceGroup,
    [string]$ReleaseStorageAccountName,
    [string]$ReleaseContainerName,
    [string]$ReleaseSubscriptionId,
    [switch]$SkipReleaseStorageCheck
)

$ErrorActionPreference = 'Stop'

$updateBicep = Join-Path $PSScriptRoot 'infrastructure/update/azuredeploy.bicep'

# -----------------------------------------------------------------------------
# 0. Resolve settings and subscription
# -----------------------------------------------------------------------------

# The settings working copies are created from Deployment/settings/templates/ on first run (see
# lib/SettingsTemplates.ps1); the update template loads them at compile time.
. (Join-Path $PSScriptRoot 'lib/SettingsTemplates.ps1')
. (Join-Path $PSScriptRoot 'lib/ReleaseDeployment.ps1')
$createdSettings = @(Initialize-DeploymentSettings -DeploymentRoot $PSScriptRoot)

if ($createdSettings.Count -gt 0) {
    Stop-ForSettingsReview -CreatedFiles $createdSettings
}

$settingsDir = Join-Path $PSScriptRoot 'settings'
$botSettings = Get-Content (Join-Path $settingsDir 'default.settings.json') -Raw | ConvertFrom-Json
$releaseSettings = Get-Content (Join-Path $settingsDir 'release.settings.json') -Raw | ConvertFrom-Json

if (-not $ResourceGroup) { $ResourceGroup = $botSettings.bot.resourceGroup }
if (-not $FunctionAppName) { $FunctionAppName = $botSettings.bot.functionAppName }
if (-not $Version) { $Version = $releaseSettings.release.defaultVersion }
if (-not $ReleaseResourceGroup) { $ReleaseResourceGroup = $releaseSettings.release.resourceGroup }
if (-not $ReleaseStorageAccountName) { $ReleaseStorageAccountName = $releaseSettings.release.storageAccountName }

# release.source — see Deploy.ps1: 'github' (GitHub Releases) or 'storage' (the default).
$releaseSource = if ($releaseSettings.release.source) { "$($releaseSettings.release.source)".ToLowerInvariant() } else { 'storage' }
$gitHubRepository = $releaseSettings.release.gitHubRepository

if ($releaseSource -eq 'github' -and -not $gitHubRepository) {
    throw "Deployment/settings/release.settings.json sets source to 'github' but has no gitHubRepository (owner/name)."
}
if ($releaseSource -eq 'storage' -and (-not $ReleaseResourceGroup -or -not $ReleaseStorageAccountName)) {
    throw "Release storage not set. Either pass -ReleaseResourceGroup and -ReleaseStorageAccountName, or fill in resourceGroup/storageAccountName in Deployment/settings/release.settings.json."
}
if (-not $ReleaseSubscriptionId) { $ReleaseSubscriptionId = $releaseSettings.release.subscriptionId }

if (-not $ResourceGroup -or -not $FunctionAppName) {
    throw "ResourceGroup/FunctionAppName not set. Either pass -ResourceGroup and -FunctionAppName, or fill in the 'bot' section of Deployment/settings/default.settings.json."
}

if ($botSettings.subscriptionId) {
    Write-Host "==> Switching active subscription to $($botSettings.subscriptionId)" -ForegroundColor Cyan
    az account set --subscription $botSettings.subscriptionId
    if ($LASTEXITCODE -ne 0) { throw "Could not switch to subscription '$($botSettings.subscriptionId)' from Deployment/settings/default.settings.json." }
}

# -----------------------------------------------------------------------------
# 0b. Resolve the channel — auto-detected from the target's own recorded
#     channel when -Channel isn't passed, so a routine update never silently
#     moves a stable deployment onto preview bits (or vice versa).
# -----------------------------------------------------------------------------

if (-not $Channel) {
    $recordedChannel = az functionapp config appsettings list `
        --name $FunctionAppName `
        --resource-group $ResourceGroup `
        --query "[?name=='AutoCert__Release__Channel'].value | [0]" `
        -o tsv
    if ($LASTEXITCODE -eq 0 -and $recordedChannel) {
        $Channel = $recordedChannel
        Write-Host "==> Detected existing channel '$Channel' from $FunctionAppName's own app settings" -ForegroundColor Cyan
    }
}
# Only reached when the target has no recorded channel yet (a pre-Phase-35 deployment) — not
# release.defaultChannel (that governs Release.ps1/Upload.ps1's PUBLISH default, 'preview'):
# an update defaults to 'stable', matching Deployment/Deploy.ps1's own default.
if (-not $Channel) { $Channel = 'stable' }

if (-not $ReleaseContainerName) {
    $ReleaseContainerName = if ($Channel -eq 'preview') { $releaseSettings.release.previewContainerName } else { $releaseSettings.release.containerName }
}

# -----------------------------------------------------------------------------
# 1. Deploy the "update" stack (app-settings-safe)
# -----------------------------------------------------------------------------

Write-Host "==> Updating $FunctionAppName in $ResourceGroup to version $Version (channel: $Channel)" -ForegroundColor Cyan

if ($releaseSource -eq 'github') {
    if ($Channel -eq 'preview') {
        throw "$FunctionAppName tracks the preview channel, but GitHub Releases only carry stable releases. Pass -Channel stable to move it to stable."
    }

    # A public URL — no SAS, no storage account.
    $package = Get-GitHubReleasePackage -Repository $gitHubRepository -Version $Version
    $appPackageUri = $package.Uri
    Write-Host "    Package: $($package.AssetName) ($($package.Tag), github.com/$gitHubRepository)" -ForegroundColor DarkGray
}
else {
    # Same pre-deployment checks Deploy.ps1 makes: that Azure can reach the release storage account
    # at all, and that the package exists — otherwise both only surface as a failed onedeploy inside ARM.
    if (-not $SkipReleaseStorageCheck) {
        Assert-ReleaseStorageReachable -StorageAccountName $ReleaseStorageAccountName -ResourceGroup $ReleaseResourceGroup -SubscriptionId $ReleaseSubscriptionId
    }

    $blobName = 'autocert-latest.zip'
    if ($Version -ne 'latest') {
        $blobName = "autocert-v$($Version -replace '^[vV]', '').zip"
    }

    # Signed here rather than by the template's own listAccountSas: this prefers your Entra ID
    # identity, so it keeps working on a release storage account with shared-key access disabled.
    $appPackageUri = Get-ReleaseBlobSasUri `
        -BlobName $blobName `
        -StorageAccountName $ReleaseStorageAccountName `
        -ResourceGroup $ReleaseResourceGroup `
        -ContainerName $ReleaseContainerName `
        -SubscriptionId $ReleaseSubscriptionId `
        -NotFoundHint "If this version hasn't been published yet, run '.\Development\Release.ps1 -Version <x.y.z>' first."
}

# A parameters file rather than inline arguments: SAS tokens contain '&', which cmd.exe (az.cmd on
# Windows) mangles on the command line.
$updateParameters = [ordered]@{
    '$schema'      = 'https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#'
    contentVersion = '1.0.0.0'
    parameters     = [ordered]@{
        functionAppName           = @{ value = $FunctionAppName }
        targetVersion             = @{ value = $Version }
        releaseResourceGroup      = @{ value = $ReleaseResourceGroup }
        releaseStorageAccountName = @{ value = $ReleaseStorageAccountName }
        releaseContainerName      = @{ value = $ReleaseContainerName }
        releaseSubscriptionId     = @{ value = [string]$ReleaseSubscriptionId }
        appPackageUri             = @{ value = $appPackageUri }
    }
}
$tempParametersFile = Join-Path $PSScriptRoot '.update-parameters.json'
$updateParameters | ConvertTo-Json -Depth 5 | Set-Content $tempParametersFile -Encoding utf8

try {
    $outputsJson = az deployment group create `
        --resource-group $ResourceGroup `
        --template-file $updateBicep `
        --parameters "@$tempParametersFile" `
        --query 'properties.outputs' `
        -o json
    if ($LASTEXITCODE -ne 0) { throw 'Update deployment failed.' }
}
finally {
    Remove-Item $tempParametersFile -Force -ErrorAction SilentlyContinue
}

$outputs = $outputsJson | ConvertFrom-Json

Write-Host ''
Write-Host "Updated $($outputs.functionAppName.value) to $($outputs.targetVersion.value) (channel: $Channel, blob: $($outputs.blobName.value))." -ForegroundColor Green
