<#
.SYNOPSIS
  One-command deployment: provisions Azure infrastructure and deploys a working,
  running AutoCert bot — by default using an already-built release
  package, so you don't need the .NET SDK or Node.js installed at all.

.DESCRIPTION
  Bicep/ARM cannot compile .NET code, so a bare `az deployment` call can only ever
  produce an empty Function App shell on its own. By default this script closes
  that gap without building anything locally: it resolves a URL for an already
  built, versioned package and passes it as Deployment/infrastructure/main.bicep's
  appPackageUri parameter. The Bicep template's "onedeploy" extension pulls and
  deploys that package as part of the same ARM deployment that provisions the
  infrastructure. One command, one deployment, no local build tools required.

  Where the package comes from is Deployment/settings/release.settings.json's
  release.source:
    github   A public repository's GitHub Releases (release.gitHubRepository).
             The download URL is public, so nothing else is needed.
    storage  A release storage account that Development/Release.ps1 publishes to.
             The script signs a short-lived, read-only SAS URL for the package,
             because onedeploy can only fetch from a URL that needs no login.

  If Deployment/settings/default.settings.json has a non-empty subscriptionId,
  this script switches the Azure CLI's active subscription to it before doing
  anything else, so deployments always land in the intended subscription
  regardless of your current `az login` context. If the release storage
  account lives in a *different* subscription
  (Deployment/settings/release.settings.json's release.subscriptionId),
  the release-storage lookups below use an explicit --subscription flag
  instead of switching the active context, so both subscriptions are usable
  in the same run.

  Pass -BuildFromSource to fall back to a from-source deployment instead: build
  the ClientApp (npm) and the Function App (dotnet) from your local working
  tree, upload that build to the release storage account, and deploy it the same
  way a published release is (ARM's "onedeploy"). Useful for testing unreleased
  changes, but requires the .NET SDK and Node.js to be installed.

  If the Function App already exists, the deployment is refused when it would
  delete or roll back settings configured from the app's own Settings page
  (ACME, DNS providers, service desk targets, ...) — run Deployment/Upgrade.ps1
  first to capture them. Pass -WhatIf to see what a deployment would change
  without changing anything.

.PARAMETER ParametersFile
  Path to a Bicep parameters JSON file for Deployment/infrastructure/main.bicep. Defaults to
  Deployment/settings/main.parameters.json, which is git-ignored. ACME endpoint/contacts and
  DNS provider selection are not deployment-time parameters — configure them
  from the app's own Settings page after first deploy. On first run, if this
  file does not exist, it is created from Deployment/settings/templates/main.parameters.example.json
  and the script stops so you can review it (region, Key Vault/monitoring
  targets, tags) before deploying.

.PARAMETER Location
  Azure region the deployment record is stored in. Defaults to the parameters
  file's own "location" (the region the resources are created in), so the two
  can't silently disagree; swedencentral only if that file has none.

.PARAMETER Version
  Which release of AutoCert to deploy, as published by Development/Release.ps1.
  Defaults to Deployment/settings/release.settings.json's release.defaultVersion (normally "latest").
  Only used when -BuildFromSource is not specified.

.PARAMETER Channel
  Which release channel to deploy from: "stable" or "preview". Defaults to
  "stable" — a deployment always starts safe, and preview is only ever an
  explicit opt-in via -Channel preview (e.g. to try out unreleased sprint
  work in a test environment). The deployed Function App remembers this
  channel (AutoCert__Release__Channel app setting), so
  Deployment/Update.ps1 can later default to matching it automatically.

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
  bot's target subscription. Defaults to Deployment/settings/release.settings.json's
  release.subscriptionId; leave both empty if release storage lives in the
  same subscription as the bot deployment.

.PARAMETER BuildFromSource
  Build the app from your local working tree (requires the .NET SDK and
  Node.js) instead of deploying a pre-built release package. The build is
  uploaded to the release storage account as autocert-buildfromsource.zip
  (overwritten on every run) and deployed from there, so this needs write access
  to that account: Storage Blob Data Contributor, or permission to list its keys.

.PARAMETER SkipTests
  Skip `dotnet test` before publishing. Only applies with -BuildFromSource.

.PARAMETER Enterprise
  Deploy in Enterprise mode (Phase 20): outbound VNet integration, inbound private
  endpoint only, private endpoints for Key Vault and storage, no storage shared keys,
  App Service Authentication with app roles enforced, and diagnostics into a
  platform-owned Log Analytics workspace. Aligned with the Well-Architected Framework
  and Enterprise Scale landing zones.

  Everything it needs comes from Deployment/settings/enterprise.settings.json, whose
  mandatory fields (VNet, both subnets, and the Entra app registration fronting the web
  UI — these have no safe auto-created default because they name resources the platform
  team, not this deployment, must own or because Bicep cannot create them at all) are
  validated in full BEFORE Azure is called, and a single run reports every missing field
  at once. Everything else this deployment can create for itself if left empty: private
  DNS zones (created and linked to the VNet, in privateDnsZones.resourceGroup) and the
  Log Analytics workspace (created in monitoring.resourceGroup, or the bot's own resource
  group if that too is left empty) — fill in a resourceGroup/subscriptionId only to steer
  where the new resource lands, or fill in the resource's own full ID instead to attach
  to something that already exists. The 'enabled' value in that file stays
  false; this switch is what turns the mode on, so the file alone never changes a
  deployment.

  Every deployment path delivers code through ARM's "onedeploy" (an ARM control-plane
  call), never Kudu, so -BuildFromSource keeps working with inbound access private-only.

  In an Enterprise-Scale landing zone the subscription and resource group are usually
  vended by the platform team already — set ParametersFile's createResourceGroups to
  false in that case (this script warns, but does not fail, if it is left true). See
  docs/enterprise/governance.md for management-group placement and policy-compliance
  guidance.

.PARAMETER EnterpriseSettingsFile
  Path to the Enterprise settings file. Defaults to
  Deployment/settings/enterprise.settings.json.

.PARAMETER AcceptPurgeProtection
  Acknowledge that Enterprise mode enables Key Vault purge protection, which is
  IRREVERSIBLE: once on, the vault and its deleted secrets cannot be permanently removed
  until the soft-delete retention window expires, so the vault name cannot be reused
  within that window. Required whenever enterprise.dataProtection.enablePurgeProtection
  is true. Set that field to false instead if you do not want purge protection.

.PARAMETER SkipEnterprisePreflight
  Skip the read-only `az` checks that confirm the integration subnet's
  'Microsoft.App/environments' delegation, which of the private DNS zones/VNet links and
  the Log Analytics workspace already exist vs. need creating, and the referenced action
  group/user-assigned identity (Enterprise mode only) before deploying, plus the
  placement.* resource group existence checks (both modes — any component whose
  createResourceGroup resolves to false must already exist). Skipping this also means
  every private DNS zone is treated as already existing and already linked (nothing gets
  auto-created), since that determination only happens here. Only useful when the
  deploying identity cannot read those resources; the deployment then fails later and
  less clearly instead.

.PARAMETER WhatIf
  Run every check, then show what the deployment would change (az deployment sub
  what-if) without deploying anything. With -BuildFromSource, nothing is built or
  uploaded; the preview shows a placeholder package URL.

.PARAMETER SkipAppSettingsCheck
  Deploy even if it would delete or roll back app settings configured from the
  existing Function App's web UI. Those settings are lost. Normally you want
  Deployment/Upgrade.ps1 instead.

.PARAMETER SkipReleaseStorageCheck
  Skip the check that Azure can download from the release storage account (its
  public network access and firewall). Only useful when a virtual network or
  private route you know about makes it reachable anyway.

.EXAMPLE
  .\Deployment\Deploy.ps1

.EXAMPLE
  .\Deployment\Deploy.ps1 -WhatIf

.EXAMPLE
  .\Deployment\Deploy.ps1 -Version 1.0.0

.EXAMPLE
  .\Deployment\Deploy.ps1 -Channel preview

.EXAMPLE
  .\Deployment\Deploy.ps1 -BuildFromSource

.EXAMPLE
  .\Deployment\Deploy.ps1 -Enterprise -AcceptPurgeProtection
#>

[CmdletBinding()]
param(
    [string]$ParametersFile = (Join-Path $PSScriptRoot 'settings/main.parameters.json'),
    [string]$Location,
    [string]$Version,
    [ValidateSet('stable', 'preview')]
    [string]$Channel,
    [string]$ReleaseResourceGroup,
    [string]$ReleaseStorageAccountName,
    [string]$ReleaseContainerName,
    [string]$ReleaseSubscriptionId,
    [switch]$BuildFromSource,
    [switch]$SkipTests,
    [switch]$Enterprise,
    [string]$EnterpriseSettingsFile = (Join-Path $PSScriptRoot 'settings/enterprise.settings.json'),
    [switch]$AcceptPurgeProtection,
    [switch]$SkipEnterprisePreflight,
    [switch]$WhatIf,
    [switch]$SkipAppSettingsCheck,
    [switch]$SkipReleaseStorageCheck
)

$ErrorActionPreference = 'Stop'

# See Development/Release.ps1 for why this is needed: with node reuse (the dotnet CLI's default), an
# MSBuild worker from `dotnet build` below can still hold a lock on a project's output DLL when
# `dotnet test` immediately rebuilds the same project moments later (-BuildFromSource path only),
# causing an intermittent MSB3027/MSB3021 "file is locked by .NET Host" copy failure.
$env:MSBUILDDISABLENODEREUSE = '1'

# -BuildFromSource is the only thing in this script that reaches outside Deployment/: the
# solution and its source live in the sibling Development/ folder (see roadmap/phase42prep.md).
$repoRoot = Join-Path (Split-Path -Parent $PSScriptRoot) 'Development'
$mainBicep = Join-Path $PSScriptRoot 'infrastructure/main.bicep'

# Helper functions live under Deployment/lib/ so this script stays a readable, top-to-bottom sequence
# of deployment steps. Dot-sourced (not imported as a module) so they share this script's scope.
. (Join-Path $PSScriptRoot 'lib/AppSettingsGuard.ps1')
. (Join-Path $PSScriptRoot 'lib/EnterpriseSettings.ps1')
. (Join-Path $PSScriptRoot 'lib/PlacementSettings.ps1')
. (Join-Path $PSScriptRoot 'lib/ReleaseDeployment.ps1')
. (Join-Path $PSScriptRoot 'lib/SettingsTemplates.ps1')

# -----------------------------------------------------------------------------
# 0. First-run guard: every Deployment/settings/*.json working copy must exist. They are created
#    from the tracked *.example.json templates and git-ignored, so nothing here is overwritten by
#    an update and no real value is ever committed. The Bicep templates load these files at
#    compile time, so this has to happen before anything else.
# -----------------------------------------------------------------------------

$createdSettings = @(Initialize-DeploymentSettings -DeploymentRoot $PSScriptRoot)

if ($createdSettings.Count -gt 0) {
    Stop-ForSettingsReview -CreatedFiles $createdSettings
}

# -----------------------------------------------------------------------------
# 0a. Enterprise guard: validate the whole Enterprise settings file up front, before
#     anything else runs and long before Azure is touched.
# -----------------------------------------------------------------------------

$enterpriseSettings = $null

if ($Enterprise) {
    Write-Host "==> Enterprise mode: validating $EnterpriseSettingsFile" -ForegroundColor Cyan

    $enterpriseSettings = Get-EnterpriseSettings -Path $EnterpriseSettingsFile
    Assert-EnterpriseSettings -Settings $enterpriseSettings -Path $EnterpriseSettingsFile -PurgeProtectionAccepted:$AcceptPurgeProtection

    # The settings file always says false; the switch is what turns the mode on, so a plain
    # `az deployment sub create` can never accidentally deploy an Enterprise topology.
    $enterpriseSettings.enabled = $true

    Write-Host '    Settings valid.' -ForegroundColor DarkGray
}

# -----------------------------------------------------------------------------
# 0b. First-run guard: a real parameters file must exist.
# -----------------------------------------------------------------------------

if (-not (Test-Path $ParametersFile)) {
    # Only reachable with a custom -ParametersFile; the default one was created above.
    $example = Join-Path $PSScriptRoot 'settings/templates/main.parameters.example.json'
    Copy-Item $example $ParametersFile
    Write-Host "Created $ParametersFile from settings/templates/main.parameters.example.json." -ForegroundColor Yellow
    Write-Host 'Review it (region, Key Vault/monitoring targets, tags), then re-run this script. ACME endpoint/contacts and DNS provider are configured from the app''s Settings page after first deploy.' -ForegroundColor Yellow
    exit 1
}

$settingsDir = Join-Path $PSScriptRoot 'settings'
$resourceSettingsDir = Join-Path $settingsDir 'resources'
$botSettings = Get-Content (Join-Path $settingsDir 'default.settings.json') -Raw | ConvertFrom-Json
$releaseSettings = Get-Content (Join-Path $settingsDir 'release.settings.json') -Raw | ConvertFrom-Json

# The deployment record's region follows the resources' own region unless told otherwise — a
# hard-coded default here used to disagree silently with a parameters file set to another region.
if (-not $Location) {
    $Location = (Get-Content $ParametersFile -Raw | ConvertFrom-Json).parameters.location.value
    if (-not $Location) { $Location = 'swedencentral' }
}

# -----------------------------------------------------------------------------
# 0b2. Dedicated Key Vault guard: a distribution target's "keyVaults" names the managedKeyVaults
#      vaults (besides the bot's own) its identity may read. Bicep can only skip a name it can't
#      match, which would silently leave that target unable to read its certificate, so a typo is
#      rejected here instead, before anything is deployed.
# -----------------------------------------------------------------------------

$managedKeyVaultNames = @($botSettings.managedKeyVaults | ForEach-Object { $_.name })
# Identity = how the target's own identity is named in its settings entry: 'identityName' (user-
# assigned only), 'identityName|system' (user-assigned, or keyVaultIdentity: "system"), 'principalId'
# (VMs/Arc), or $null (App Service/Front Door: a tenant-wide Microsoft principal, no identity field).
$keyVaultTargetSettings = @(
    @{ File = 'appgw.settings.json';         Array = 'applicationGateways';    Identity = 'identityName' }
    @{ File = 'apim.settings.json';          Array = 'apiManagementServices';  Identity = 'identityName|system' }
    @{ File = 'containerapps.settings.json'; Array = 'containerApps';          Identity = 'identityName|system' }
    @{ File = 'aks.settings.json';           Array = 'aksClusters';            Identity = 'identityName' }
    @{ File = 'vm.settings.json';            Array = 'virtualMachines';        Identity = 'principalId' }
    @{ File = 'arc.settings.json';           Array = 'arcMachines';            Identity = 'principalId' }
    @{ File = 'appservice.settings.json';    Array = 'appServiceSites';        Identity = $null }
    @{ File = 'frontdoor.settings.json';     Array = 'frontDoorProfiles';      Identity = $null }
)
foreach ($target in $keyVaultTargetSettings) {
    $targetSettings = Get-Content (Join-Path $resourceSettingsDir $target.File) -Raw | ConvertFrom-Json
    foreach ($entry in @($targetSettings.($target.Array))) {
        $where = "Deployment/settings/resources/$($target.File): '$($entry.name)'"

        if ($entry.keyVaultIdentity) {
            if ($target.Identity -ne 'identityName|system') {
                throw "$where sets keyVaultIdentity, which this target type doesn't support$(if ($target.Identity -eq 'identityName') { ' — use identityName instead' })."
            }
            if ($entry.keyVaultIdentity -ne 'system') {
                throw "$where sets keyVaultIdentity to '$($entry.keyVaultIdentity)'; the only valid value is 'system' (use identityName for a user-assigned identity)."
            }
            if ($entry.identityName) {
                throw "$where sets both keyVaultIdentity and identityName — pick one."
            }
        }

        $vaultNames = @($entry.keyVaults | Where-Object { $_ })
        if ($vaultNames.Count -gt 0 -and $target.Identity -in @('identityName', 'identityName|system') -and -not ($entry.identityName -or $entry.keyVaultIdentity)) {
            throw "$where lists keyVaults but no identity to grant them to — set identityName$(if ($target.Identity -eq 'identityName|system') { ' or keyVaultIdentity: "system"' })."
        }
        foreach ($vaultName in $vaultNames) {
            if ($managedKeyVaultNames -notcontains $vaultName) {
                throw "$where lists keyVaults entry '$vaultName', which isn't in default.settings.json's managedKeyVaults ($(if ($managedKeyVaultNames) { $managedKeyVaultNames -join ', ' } else { 'empty' })). Add the vault to managedKeyVaults first, or fix the name."
            }
        }
    }
}

# -----------------------------------------------------------------------------
# 0c. Placement guard: validate Deployment/settings/default.settings.json's placement block (GUID
#     shapes). subscriptionId without a resourceGroup is valid — Deployment/infrastructure/main.bicep then falls
#     back to botResourceGroupName (the naming-standard shared resource group name) in that
#     subscription instead of this deployment's own. Runs in BOTH modes — placement is not an
#     Enterprise-only feature. File-only, so it runs before any Azure call, same philosophy as
#     Assert-EnterpriseSettings above.
# -----------------------------------------------------------------------------

Assert-PlacementSettings -Placement $botSettings.placement -Path (Join-Path $settingsDir 'default.settings.json')

# -----------------------------------------------------------------------------
# 0d. Resource-group creation guidance (Phase 20 step 20.8), generalized per-component. Not a hard
#     block — some Enterprise-Scale setups do let the deploying identity create its own resource
#     group — but the common case is a platform-vended subscription/resource group, where this
#     deployment attempting to create one it doesn't own is either redundant or blocked by the
#     platform's own RBAC. Read directly from the parameters file: createResourceGroups is a
#     main.bicep parameter, not part of enterprise.settings.json, so it isn't covered by
#     Assert-EnterpriseSettings. Enterprise-gated (as before) since this guidance is specifically
#     about Enterprise-Scale landing zone conventions; standard deployments creating their own
#     resource groups is the normal, unremarkable case.
# -----------------------------------------------------------------------------

if ($Enterprise) {
    $createResourceGroupsCheck = Get-Content $ParametersFile -Raw | ConvertFrom-Json
    $createResourceGroupsValue = $true # main.bicep's own default when the parameter is omitted entirely

    if ($createResourceGroupsCheck.parameters.PSObject.Properties.Match('createResourceGroups').Count -gt 0) {
        $createResourceGroupsValue = $createResourceGroupsCheck.parameters.createResourceGroups.value
    }

    foreach ($componentName in @('compute', 'storage', 'keyVault', 'logAnalytics')) {
        $component = $botSettings.placement.$componentName
        $effectiveCreate = Resolve-PlacementCreateResourceGroup -Component $component -CreateResourceGroups $createResourceGroupsValue

        if ($effectiveCreate) {
            $targetRg = if ($component -and $component.resourceGroup) { $component.resourceGroup } else { "the bot's shared resource group" }
            Write-Warning "placement.$componentName resolves to createResourceGroup = true (resource group: $targetRg) — this deployment will try to create it. In an Enterprise-Scale landing zone the subscription and resource group are normally vended by the platform team already; set placement.$componentName.createResourceGroup to false (or the top-level createResourceGroups to false) to reference the existing one instead. See docs/enterprise/governance.md."
        }
    }
}

if (-not $Version) { $Version = $releaseSettings.release.defaultVersion }
# Deliberately not release.defaultChannel (that governs Release.ps1/Upload.ps1's PUBLISH default,
# 'preview'): a deployment defaults to 'stable' — the safe choice for provisioning infrastructure —
# and preview is only ever an explicit opt-in via -Channel preview.
if (-not $Channel) { $Channel = 'stable' }
# Normalize case: PowerShell's own -eq is case-insensitive, but the ARM template's 'channel'
# parameter has a case-sensitive allowedValues check ('stable'/'preview' only) — '-Channel Preview'
# would otherwise pass every check in this script and then fail deep inside the ARM deployment.
$Channel = $Channel.ToLowerInvariant()

# release.source: 'github' deploys a public repository's GitHub Releases, 'storage' (the default,
# and what every settings file from before this key existed means) a release storage account.
$releaseSource = if ($releaseSettings.release.source) { "$($releaseSettings.release.source)".ToLowerInvariant() } else { 'storage' }
$gitHubRepository = $releaseSettings.release.gitHubRepository

if ($releaseSource -eq 'github') {
    if (-not $gitHubRepository) {
        throw "Deployment/settings/release.settings.json sets source to 'github' but has no gitHubRepository (owner/name)."
    }
    if ($Channel -eq 'preview') {
        throw "GitHub Releases only carry stable releases; -Channel preview needs release.source 'storage'."
    }
}
elseif ($releaseSource -ne 'storage') {
    throw "Deployment/settings/release.settings.json has release.source '$releaseSource'; use 'github' or 'storage'."
}

# The storage account is needed for every storage-sourced deployment, and for -BuildFromSource
# whatever the source, since a local build is uploaded there before it is deployed.
$usesReleaseStorage = $releaseSource -eq 'storage' -or $BuildFromSource

if (-not $ReleaseResourceGroup) { $ReleaseResourceGroup = $releaseSettings.release.resourceGroup }
if (-not $ReleaseStorageAccountName) { $ReleaseStorageAccountName = $releaseSettings.release.storageAccountName }
if ($usesReleaseStorage -and (-not $ReleaseResourceGroup -or -not $ReleaseStorageAccountName)) {
    $why = if ($releaseSource -eq 'github') { ' -BuildFromSource uploads the local build to a release storage account of your own, even with source "github".' } else { '' }
    throw "Release storage not set.$why Either pass -ReleaseResourceGroup and -ReleaseStorageAccountName, or fill in resourceGroup/storageAccountName in Deployment/settings/release.settings.json."
}
if (-not $ReleaseContainerName) {
    $ReleaseContainerName = if ($Channel -eq 'preview') { $releaseSettings.release.previewContainerName } else { $releaseSettings.release.containerName }
}
if (-not $ReleaseSubscriptionId) { $ReleaseSubscriptionId = $releaseSettings.release.subscriptionId }

if ($botSettings.subscriptionId) {
    Write-Host "==> Switching active subscription to $($botSettings.subscriptionId)" -ForegroundColor Cyan
    az account set --subscription $botSettings.subscriptionId
    if ($LASTEXITCODE -ne 0) { throw "Could not switch to subscription '$($botSettings.subscriptionId)' from Deployment/settings/default.settings.json." }
}

# Read-only Azure lookups for the resources Enterprise mode expects to already exist. Run here,
# after the subscription context is settled but before anything is deployed.
if ($Enterprise -and -not $SkipEnterprisePreflight) {
    Assert-EnterprisePreflight -Settings $enterpriseSettings -BotResourceGroup $botSettings.bot.resourceGroup
}
elseif ($Enterprise -and $enterpriseSettings.network.privateEndpointSubnetAddressPrefix) {
    # Only the preflight can tell whether the subnet already exists; without it, never create one
    # (a PUT over an existing subnet would drop its NSG/route table).
    Write-Warning "network.privateEndpointSubnetAddressPrefix is ignored with -SkipEnterprisePreflight: the private endpoint subnet must already exist."
    $enterpriseSettings.network | Add-Member -MemberType NoteProperty -Name 'privateEndpointSubnetAddressPrefix' -Value '' -Force
}

# Same placement.* existence check as 0c above, but for the pieces that DO need an `az` call (an
# explicit createResourceGroup: false resource group must already exist) — run once the
# subscription context is settled, same as the Enterprise preflight above. Both modes.
if (-not $SkipEnterprisePreflight) {
    $createResourceGroupsForPreflight = $true
    $parametersForPreflight = Get-Content $ParametersFile -Raw | ConvertFrom-Json
    if ($parametersForPreflight.parameters.PSObject.Properties.Match('createResourceGroups').Count -gt 0) {
        $createResourceGroupsForPreflight = $parametersForPreflight.parameters.createResourceGroups.value
    }

    Assert-PlacementPreflight -Placement $botSettings.placement -CreateResourceGroups $createResourceGroupsForPreflight
}

# Azure — not this machine — downloads the package, so a release storage firewall that only admits
# your own IP has to be caught here rather than as a 403 deep inside the ARM deployment.
if ($usesReleaseStorage -and -not $SkipReleaseStorageCheck) {
    Assert-ReleaseStorageReachable -StorageAccountName $ReleaseStorageAccountName -ResourceGroup $ReleaseResourceGroup -SubscriptionId $ReleaseSubscriptionId
}

# main.bicep redeclares the Function App's whole app-settings list, so a redeploy deletes anything
# configured from the web UI since the last Upgrade.ps1 — refuse that rather than lose it silently.
if (-not $SkipAppSettingsCheck) {
    $existingFunctionApp = Resolve-ExistingBotFunctionApp -BotSettings $botSettings

    if ($existingFunctionApp) {
        Assert-AppSettingsPreserved -ParametersFile $ParametersFile -ResourceGroup $existingFunctionApp.ResourceGroup -FunctionAppName $existingFunctionApp.Name -WarnOnly:$WhatIf
    }
}

$deploymentName = "autocert-$(Get-Date -Format 'yyyyMMddHHmmss')"

if ($BuildFromSource) {
    # -------------------------------------------------------------------------
    # Build from the local working tree, upload it to release storage, and deploy it from there —
    # the same "onedeploy" path a published release takes below. One path for every mode: Kudu
    # (config-zip) is unreachable once Enterprise inbound access is private-only, and keeping a
    # second, Kudu-based path for the standard mode only meant two ways to get code on the app.
    # -------------------------------------------------------------------------

    # Fixed blob name (not version-numbered): this is a local dev/test build, never a real
    # published release, and reusing the name means every run simply overwrites the last one.
    $blobName = 'autocert-buildfromsource.zip'

    if ($WhatIf) {
        # Nothing is built or uploaded for a preview; the onedeploy resource just shows this URL.
        $appPackageUri = "https://$ReleaseStorageAccountName.blob.core.windows.net/$ReleaseContainerName/$blobName"
    }
    else {
        $solution = Join-Path $repoRoot 'AutoCert.slnx'
        $appProject = Join-Path $repoRoot 'src\AutoCert.App\AutoCert.App.csproj'
        $clientAppDir = Join-Path $repoRoot 'src\AutoCert.App\ClientApp'
        $publishDir = Join-Path $PSScriptRoot '.publish'
        $zipPath = Join-Path $PSScriptRoot '.publish-app.zip'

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

        Write-Host '==> Packaging zip' -ForegroundColor Cyan
        if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
        Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zipPath

        Write-Host "==> Uploading local build to release storage ($ReleaseStorageAccountName/$ReleaseContainerName/$blobName)" -ForegroundColor Cyan
        Send-ReleaseBlob `
            -FilePath $zipPath `
            -BlobName $blobName `
            -StorageAccountName $ReleaseStorageAccountName `
            -ResourceGroup $ReleaseResourceGroup `
            -ContainerName $ReleaseContainerName `
            -SubscriptionId $ReleaseSubscriptionId

        $appPackageUri = Get-ReleaseBlobSasUri `
            -BlobName $blobName `
            -StorageAccountName $ReleaseStorageAccountName `
            -ResourceGroup $ReleaseResourceGroup `
            -ContainerName $ReleaseContainerName `
            -SubscriptionId $ReleaseSubscriptionId
    }
}
elseif ($releaseSource -eq 'github') {
    # -------------------------------------------------------------------------
    # Deploy a published release straight from GitHub Releases. A public URL,
    # so no storage account, SAS or local build tools are involved.
    # -------------------------------------------------------------------------

    Write-Host "==> Resolving release package (version: $Version, from github.com/$gitHubRepository)" -ForegroundColor Cyan

    $package = Get-GitHubReleasePackage -Repository $gitHubRepository -Version $Version
    $appPackageUri = $package.Uri
    $blobName = "$($package.AssetName) ($($package.Tag))"
}
else {
    # -------------------------------------------------------------------------
    # Default: deploy a pre-built release package from the release storage
    # account. No local build tools required — infra and code land in a single
    # ARM deployment.
    # -------------------------------------------------------------------------

    $blobName = 'autocert-latest.zip'
    if ($Version -ne 'latest') {
        $normalizedVersion = $Version
        if ($normalizedVersion.StartsWith('v')) { $normalizedVersion = $normalizedVersion.Substring(1) }
        $blobName = "autocert-v$normalizedVersion.zip"
    }

    Write-Host "==> Resolving release package (version: $Version, channel: $Channel)" -ForegroundColor Cyan

    $appPackageUri = Get-ReleaseBlobSasUri `
        -BlobName $blobName `
        -StorageAccountName $ReleaseStorageAccountName `
        -ResourceGroup $ReleaseResourceGroup `
        -ContainerName $ReleaseContainerName `
        -SubscriptionId $ReleaseSubscriptionId `
        -NotFoundHint "If this version hasn't been published yet, run '.\Development\Release.ps1 -Version <x.y.z>' first, or use -BuildFromSource to deploy from your local working tree instead."
}

Write-Host "==> $(if ($WhatIf) { 'What-if: previewing' } else { 'Deploying' }) infrastructure + application code" -ForegroundColor Cyan
Write-Host "    Package: $blobName" -ForegroundColor DarkGray

$outputs = Invoke-InfrastructureDeployment `
    -ParametersFile $ParametersFile `
    -AppPackageUri $appPackageUri `
    -DeploymentName $deploymentName `
    -Location $Location `
    -MainBicepPath $mainBicep `
    -WorkingDirectory $PSScriptRoot `
    -Channel $Channel `
    -Enterprise:$Enterprise `
    -EnterpriseSettings $enterpriseSettings `
    -BotSettings $botSettings `
    -PreviewOnly:$WhatIf

if ($WhatIf) {
    # The steps below (first-party Key Vault grants, Entra app ownership) act on the deployment's
    # outputs, which a preview does not have — they are idempotent and run on the real deployment.
    Write-Host ''
    Write-Host 'What-if complete. Nothing was deployed or changed.' -ForegroundColor Green
    exit 0
}

$functionAppName = $outputs.functionAppName.value
# computeResourceGroupName (not botResourceGroupName) — compute may live in its own resource group
# under placement.compute, and this is the RG the Function App itself is actually in; equal to
# botResourceGroupName whenever placement is left at its default.
$botResourceGroup = $outputs.computeResourceGroupName.value

Write-Host "==> Infrastructure ready: $functionAppName in $botResourceGroup" -ForegroundColor Green

# -----------------------------------------------------------------------------
# Target → Key Vault for targets that read certificates through a tenant-wide Microsoft
# first-party service principal rather than an identity of their own:
#   - App Service imports Microsoft.Web/certificates from Key Vault as the "Microsoft Azure App
#     Service" resource provider (app id abfa0a7c-a6b6-4736-8310-5855508787cd).
#   - Front Door Standard/Premium reads customer certificates as "Microsoft.AzureFrontDoor-Cdn"
#     (app id 205478c0-bd83-4e1b-a9d6-db63a3e1e1c8).
# Both app ids are the same in every tenant, but resolving them to a tenant-specific object id needs
# Graph, which Bicep can't do cleanly — so this lives here with the script's other "az cli fills a
# Bicep gap" steps. Same rule as every other target (Deployment/infrastructure/bot/azuredeploy.bicep's
# targetIdentityKeyVaultGrants): the bot's own vault, plus the managedKeyVaults vaults listed in the
# targets' own "keyVaults". Because ONE principal serves every site/profile in the tenant, it gets the
# union of all their keyVaults. Only attempted when that target type is actually configured.
# Idempotent: an existing assignment (including one made by hand) is left alone, so this never
# fails with RoleAssignmentExists.
# -----------------------------------------------------------------------------

$keyVaultResourceId = $outputs.keyVaultResourceId.value

function Resolve-ManagedKeyVaultResourceId([string]$Name) {
    $vault = @($botSettings.managedKeyVaults) | Where-Object { $_.name -eq $Name } | Select-Object -First 1
    $subscriptionArgs = @()
    if ($vault.subscriptionId) { $subscriptionArgs = @('--subscription', $vault.subscriptionId) }
    $id = az keyvault show --name $vault.name --resource-group $vault.resourceGroup --query id -o tsv @subscriptionArgs
    if ($LASTEXITCODE -ne 0 -or -not $id) { throw "Could not resolve managedKeyVaults vault '$Name' (resource group '$($vault.resourceGroup)')." }
    return $id
}

function Grant-FirstPartyKeyVaultAccess {
    param(
        [string]$DisplayName,
        [string]$AppId,
        [string[]]$VaultNames,
        # Front Door's principal isn't provisioned in a tenant until it's registered once; App
        # Service's is provisioned automatically by the Microsoft.Web resource provider.
        [switch]$RegisterIfMissing,
        # Fail the deployment (App Service, as before) or only warn (Front Door, new in 1.1.0).
        [switch]$Required
    )

    Write-Host "==> Ensuring $DisplayName can read Key Vault secrets" -ForegroundColor Cyan

    $objectId = az ad sp show --id $AppId --query id -o tsv 2>$null
    if ((-not $objectId) -and $RegisterIfMissing) {
        Write-Host "    Registering the $DisplayName service principal in this tenant" -ForegroundColor DarkGray
        $objectId = az ad sp create --id $AppId --query id -o tsv 2>$null
    }

    $vaultResourceIds = @($keyVaultResourceId) + @($VaultNames | Sort-Object -Unique | ForEach-Object { Resolve-ManagedKeyVaultResourceId $_ })
    $manualHint = ($vaultResourceIds | ForEach-Object { "az role assignment create --assignee-object-id <object id of app $AppId> --assignee-principal-type ServicePrincipal --role 'Key Vault Secrets User' --scope $_" }) -join [Environment]::NewLine

    if (-not $objectId) {
        $message = "Could not resolve $DisplayName's service principal (app id $AppId) in this tenant$(if ($RegisterIfMissing) { ', and registering it failed' }). Certificates can't be read from Key Vault for this target type until it is granted manually:$([Environment]::NewLine)$manualHint"
        if ($Required) { throw $message }
        Write-Warning $message
        return
    }

    foreach ($vaultResourceId in $vaultResourceIds) {
        $vaultName = ($vaultResourceId -split '/')[-1]
        $existingAssignment = az role assignment list --assignee $objectId --scope $vaultResourceId --role 'Key Vault Secrets User' --query '[0].id' -o tsv
        if ($existingAssignment) {
            Write-Host "    $vaultName : already granted." -ForegroundColor DarkGray
            continue
        }
        az role assignment create --assignee-object-id $objectId --assignee-principal-type ServicePrincipal --role 'Key Vault Secrets User' --scope $vaultResourceId | Out-Null
        if ($LASTEXITCODE -ne 0) {
            $message = "Could not grant $DisplayName access to Key Vault '$vaultName'."
            if ($Required) { throw $message }
            Write-Warning $message
            continue
        }
        Write-Host "    $vaultName : granted." -ForegroundColor DarkGray
    }
}

$appServiceSettings = Get-Content (Join-Path $resourceSettingsDir 'appservice.settings.json') -Raw | ConvertFrom-Json
if ($keyVaultResourceId -and @($appServiceSettings.appServiceSites).Count -gt 0) {
    Grant-FirstPartyKeyVaultAccess -DisplayName 'the Microsoft Azure App Service resource provider' `
        -AppId 'abfa0a7c-a6b6-4736-8310-5855508787cd' `
        -VaultNames @($appServiceSettings.appServiceSites | ForEach-Object { $_.keyVaults } | Where-Object { $_ }) `
        -Required
}

$frontDoorSettings = Get-Content (Join-Path $resourceSettingsDir 'frontdoor.settings.json') -Raw | ConvertFrom-Json
if ($keyVaultResourceId -and @($frontDoorSettings.frontDoorProfiles).Count -gt 0) {
    Grant-FirstPartyKeyVaultAccess -DisplayName 'Azure Front Door (Microsoft.AzureFrontDoor-Cdn)' `
        -AppId '205478c0-bd83-4e1b-a9d6-db63a3e1e1c8' `
        -VaultNames @($frontDoorSettings.frontDoorProfiles | ForEach-Object { $_.keyVaults } | Where-Object { $_ }) `
        -RegisterIfMissing
}

# -----------------------------------------------------------------------------
# Entra ID Application ownership: the automated equivalent of
# docs/setup/entra-id/requirements.md's step 2 `az ad app owner add` — add the bot's own identity
# as an Owner of every App Registration listed in Deployment/settings/resources/entraid.settings.json's
# `applications`, so rotation can be turned on for it from the web UI without a manual command.
# Two of the bot's own supporting app registrations are always included too, so it can manage
# itself: the optional Entra reader app (default.settings.json's entraReaderApp, when configured)
# and the Easy Auth app registration for whichever deployment mode is in play (created by
# Deployment/Pre-install.ps1, Phase 40 Part 1) — enterprise.settings.json's
# authentication.clientId in -Enterprise mode, or default.settings.json's own authentication.clientId
# on the standard path.
# This never removes ownership — an application dropped from the list simply stops being touched,
# it keeps whatever ownership it already has (see docs/setup/entra-id/troubleshooting.md to revoke
# by hand). One unresolvable or ungrantable entry warns and is skipped rather than failing the
# whole deployment, since the point of a list is that most entries should still succeed.
# -----------------------------------------------------------------------------

$botObjectId = $outputs.functionAppPrincipalId.value
if ($botObjectId) {
    $entraSettings = Get-Content (Join-Path $resourceSettingsDir 'entraid.settings.json') -Raw | ConvertFrom-Json

    $appsToOwn = [System.Collections.Generic.List[object]]::new()
    foreach ($app in @($entraSettings.applications)) {
        if ($app -and $app.applicationId) {
            $label = if ($app.displayName) { $app.displayName } else { $app.applicationId }
            $appsToOwn.Add([pscustomobject]@{ ApplicationId = $app.applicationId; Label = $label })
        }
    }
    if ($botSettings.entraReaderApp -and $botSettings.entraReaderApp.applicationId) {
        $appsToOwn.Add([pscustomobject]@{ ApplicationId = $botSettings.entraReaderApp.applicationId; Label = 'Entra reader app' })
    }
    if ($Enterprise -and $enterpriseSettings.authentication.clientId) {
        $appsToOwn.Add([pscustomobject]@{ ApplicationId = $enterpriseSettings.authentication.clientId; Label = 'Easy Auth app' })
    }
    elseif (-not $Enterprise -and $botSettings.authentication -and $botSettings.authentication.clientId) {
        $appsToOwn.Add([pscustomobject]@{ ApplicationId = $botSettings.authentication.clientId; Label = 'Easy Auth app' })
    }

    if ($appsToOwn.Count -gt 0) {
        Write-Host "==> Ensuring the bot is an Owner of $($appsToOwn.Count) Entra ID Application(s)" -ForegroundColor Cyan

        foreach ($app in $appsToOwn) {
            try {
                $appObjectId = az ad app show --id $app.ApplicationId --query id -o tsv 2>$null
                if ($LASTEXITCODE -ne 0 -or -not $appObjectId) {
                    Write-Warning "    $($app.Label) ($($app.ApplicationId)): no App Registration found with this Application ID in the current tenant — skipped."
                    continue
                }

                $existingOwnerIds = @(az ad app owner list --id $appObjectId --query '[].id' -o tsv 2>$null)
                if ($existingOwnerIds -contains $botObjectId) {
                    Write-Host "    $($app.Label): already an owner. Skipped." -ForegroundColor DarkGray
                }
                else {
                    az ad app owner add --id $appObjectId --owner-object-id $botObjectId | Out-Null
                    if ($LASTEXITCODE -ne 0) { throw "az ad app owner add failed (exit code $LASTEXITCODE)." }
                    Write-Host "    $($app.Label): added as owner." -ForegroundColor DarkGray
                }
            }
            catch {
                Write-Warning "    $($app.Label) ($($app.ApplicationId)): could not add the bot as Owner — $($_.Exception.Message). Add it manually: az ad app owner add --id <application-object-id> --owner-object-id $botObjectId. See docs/setup/entra-id/requirements.md."
            }
        }
    }
}

Write-Host ''
Write-Host "Done. '$functionAppName' is live in resource group '$botResourceGroup' and running the AutoCert bot (channel: $Channel)." -ForegroundColor Green

# Per-component resource-group summary — only printed when placement actually spreads something
# beyond the shared default, so a standard deployment's output stays exactly as terse as before.
$sharedResourceGroup = $outputs.botResourceGroupName.value
$placementSummary = [System.Collections.Generic.List[string]]::new()

if ($outputs.storageResourceGroupName.value -and $outputs.storageResourceGroupName.value -ne $sharedResourceGroup) {
    $placementSummary.Add("    Storage:       $($outputs.storageResourceGroupName.value) (subscription $($outputs.storageResourceGroupSubscriptionId.value))")
}
if ($outputs.keyVaultResourceGroupName.value -and $outputs.keyVaultResourceGroupName.value -ne $sharedResourceGroup) {
    $placementSummary.Add("    Key Vault:     $($outputs.keyVaultResourceGroupName.value) (subscription $($outputs.keyVaultResourceGroupSubscriptionId.value))")
}
if ($outputs.logAnalyticsResourceGroupName.value -and $outputs.logAnalyticsResourceGroupName.value -ne $sharedResourceGroup) {
    $placementSummary.Add("    Log Analytics: $($outputs.logAnalyticsResourceGroupName.value) (subscription $($outputs.logAnalyticsResourceGroupSubscriptionId.value))")
}

if ($placementSummary.Count -gt 0) {
    Write-Host "Compute:           $botResourceGroup (subscription $($outputs.computeResourceGroupSubscriptionId.value))" -ForegroundColor DarkGray
    $placementSummary | ForEach-Object { Write-Host $_ -ForegroundColor DarkGray }
}
