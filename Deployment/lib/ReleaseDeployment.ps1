<#
.SYNOPSIS
  Release-storage and infrastructure-deployment helpers for Deployment/Deploy.ps1 and
  Deployment/Update.ps1.

.DESCRIPTION
  Dot-sourced by Deploy.ps1 and Update.ps1. Every way of getting code onto the Function App goes
  through the release storage account and ARM's "onedeploy" extension: a published release, and a
  -BuildFromSource build alike (the latter is uploaded there first). That keeps one deployment
  path for every mode — including Enterprise, where Kudu is unreachable once inbound access is
  private-only.

  Storage data-plane access prefers your own `az login` identity (Entra ID) and only falls back to
  the account key when that is not authorized, so a release storage account with shared-key
  access disabled works as long as you hold a Storage Blob Data role on it.
#>

function Get-ReleaseSubscriptionArgs([string]$SubscriptionId) {
    # Explicit --subscription (rather than a global `az account set`) because release storage can
    # live in a different subscription than the one already active for the bot deployment.
    if ($SubscriptionId) { return @('--subscription', $SubscriptionId) }
    return @()
}

<#
.SYNOPSIS
  Fails early when Azure would not be able to download a package from the release storage account.
.DESCRIPTION
  "onedeploy" fetches the package from Azure's side, not from this machine, so a storage firewall
  that only admits your own IP lets every local check pass and then fails the deployment itself
  with a 403 deep inside ARM — which reads like a Bicep or permissions problem. Checked here from
  the management plane instead, before anything is deployed.
#>
function Assert-ReleaseStorageReachable {
    param(
        [Parameter(Mandatory)][string]$StorageAccountName,
        [Parameter(Mandatory)][string]$ResourceGroup,
        [string]$SubscriptionId
    )

    $subscriptionArgs = Get-ReleaseSubscriptionArgs $SubscriptionId

    $accountJson = az storage account show --name $StorageAccountName --resource-group $ResourceGroup --query '{publicNetworkAccess: publicNetworkAccess, rules: networkRuleSet}' -o json @subscriptionArgs
    if ($LASTEXITCODE -ne 0 -or -not $accountJson) {
        throw "Could not read release storage account '$StorageAccountName' in resource group '$ResourceGroup'."
    }

    $account = $accountJson | ConvertFrom-Json
    $override = 'Pass -SkipReleaseStorageCheck to deploy anyway if you know Azure can reach it by another route.'

    if ($account.publicNetworkAccess -eq 'Disabled') {
        throw "Release storage account '$StorageAccountName' has public network access disabled, so Azure cannot download the release package from it during deployment. Enable public network access on it (the package is still only readable through a short-lived SAS link). $override"
    }

    if ($account.rules.defaultAction -eq 'Deny') {
        $hasNetworkRoute = @($account.rules.virtualNetworkRules).Count -gt 0 -or @($account.rules.resourceAccessRules).Count -gt 0

        $message = "Release storage account '$StorageAccountName' has its firewall set to deny by default$(if (@($account.rules.ipRules).Count -gt 0) { " (allowed IPs: $(@($account.rules.ipRules | ForEach-Object { $_.ipAddressOrRange }) -join ', '))" }). " +
            'The package download happens from Azure, not from this machine, so it is refused with a 403 and the deployment fails. ' +
            "Fix: add the Function App as an allowed resource instance under the account's Networking settings, or allow public access with: az storage account update --name $StorageAccountName --resource-group $ResourceGroup --default-action Allow$(if ($SubscriptionId) { " --subscription $SubscriptionId" })"

        if (-not $hasNetworkRoute) {
            throw "$message. $override"
        }

        # A virtual network or resource-instance rule might be exactly what lets the Function App
        # through (e.g. an Enterprise deployment's integration subnet), so this is not certain to fail.
        Write-Warning "$message — unless one of its virtual network / resource instance rules admits the Function App."
    }
}

<#
.SYNOPSIS
  A short-lived, read-only SAS URL for one release blob, after checking the blob exists.
.DESCRIPTION
  Prefers a user delegation SAS, signed with your own Entra ID identity (needs Storage Blob Data
  Reader/Contributor, or Storage Blob Delegator, on the account) — no account key involved, and it
  works on an account with shared-key access disabled. Falls back to an account-key SAS, as this
  script always used, when that is not authorized.
#>
function Get-ReleaseBlobSasUri {
    param(
        [Parameter(Mandatory)][string]$BlobName,
        [Parameter(Mandatory)][string]$StorageAccountName,
        [Parameter(Mandatory)][string]$ResourceGroup,
        [Parameter(Mandatory)][string]$ContainerName,
        [string]$SubscriptionId,
        [string]$NotFoundHint = ''
    )

    $subscriptionArgs = Get-ReleaseSubscriptionArgs $SubscriptionId

    $blobEndpoint = az storage account show --name $StorageAccountName --resource-group $ResourceGroup --query 'primaryEndpoints.blob' -o tsv @subscriptionArgs
    if ($LASTEXITCODE -ne 0 -or -not $blobEndpoint) { throw 'Could not read the release storage account blob endpoint.' }

    $sasExpiry = (Get-Date).ToUniversalTime().AddHours(1).ToString('yyyy-MM-ddTHH:mm:ssZ')
    $sasArgs = @('--account-name', $StorageAccountName, '--container-name', $ContainerName, '--name', $BlobName, '--permissions', 'r', '--expiry', $sasExpiry, '--https-only', '-o', 'tsv')

    $authArgs = @('--auth-mode', 'login')
    $sasToken = az storage blob generate-sas @sasArgs --as-user @authArgs 2>$null

    if ($LASTEXITCODE -ne 0 -or -not $sasToken) {
        Write-Host "    No Storage Blob Data role on '$StorageAccountName' for your identity; using the account key instead." -ForegroundColor DarkGray

        $storageKey = az storage account keys list --account-name $StorageAccountName --resource-group $ResourceGroup --query '[0].value' -o tsv @subscriptionArgs 2>$null
        if ($LASTEXITCODE -ne 0 -or -not $storageKey) {
            throw "Could not sign a download link for '$BlobName' on release storage account '$StorageAccountName': your identity has neither a Storage Blob Data role (Reader or higher) on it nor permission to list its keys — or shared-key access is disabled on it, in which case only the role will do."
        }

        $authArgs = @('--account-key', $storageKey)
        $sasToken = az storage blob generate-sas @sasArgs @authArgs
        if ($LASTEXITCODE -ne 0 -or -not $sasToken) { throw "Could not generate a SAS token for '$BlobName'." }
    }

    # generate-sas signs a link for any name, existing or not — without this a mistyped -Version
    # only surfaced as a failed onedeploy deep inside the ARM deployment.
    $exists = az storage blob exists --account-name $StorageAccountName --container-name $ContainerName --name $BlobName @authArgs --query exists -o tsv 2>$null
    if ($LASTEXITCODE -ne 0) {
        # Storage Blob Delegator can sign but not read, so an unanswerable check is not a failure.
        Write-Warning "Could not verify that '$BlobName' exists in '$ContainerName' (no read access); continuing."
    }
    elseif ($exists -ne 'true') {
        $hint = if ($NotFoundHint) { " $NotFoundHint" } else { '' }
        throw "Release package '$BlobName' was not found in container '$ContainerName' of '$StorageAccountName'.$hint"
    }

    return "$blobEndpoint$ContainerName/$BlobName`?$sasToken"
}

<#
.SYNOPSIS
  Uploads a local file to the release storage account, overwriting a blob of the same name.
.DESCRIPTION
  Same identity-first, account-key-fallback order as Get-ReleaseBlobSasUri; uploading with your
  own identity needs Storage Blob Data Contributor on the account.
#>
function Send-ReleaseBlob {
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [Parameter(Mandatory)][string]$BlobName,
        [Parameter(Mandatory)][string]$StorageAccountName,
        [Parameter(Mandatory)][string]$ResourceGroup,
        [Parameter(Mandatory)][string]$ContainerName,
        [string]$SubscriptionId
    )

    $uploadArgs = @('--account-name', $StorageAccountName, '--container-name', $ContainerName, '--name', $BlobName, '--file', $FilePath, '--overwrite', '--output', 'none')

    az storage blob upload @uploadArgs --auth-mode login 2>$null
    if ($LASTEXITCODE -eq 0) { return }

    Write-Host "    No Storage Blob Data Contributor role on '$StorageAccountName' for your identity; using the account key instead." -ForegroundColor DarkGray

    $subscriptionArgs = Get-ReleaseSubscriptionArgs $SubscriptionId
    $storageKey = az storage account keys list --account-name $StorageAccountName --resource-group $ResourceGroup --query '[0].value' -o tsv @subscriptionArgs 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $storageKey) {
        throw "Could not upload '$BlobName' to release storage account '$StorageAccountName': your identity has neither Storage Blob Data Contributor on it nor permission to list its keys."
    }

    az storage blob upload @uploadArgs --account-key $storageKey
    if ($LASTEXITCODE -ne 0) { throw "Failed to upload '$BlobName' to release storage." }
}

<#
.SYNOPSIS
  The download URL of a published release's package on GitHub Releases (release.source "github").
.DESCRIPTION
  'latest' is GitHub's own latest release (newest, not a draft or pre-release); anything else is
  looked up by its tag (v1.2.3). The URL needs no SAS or credentials — the repository is public.
.OUTPUTS
  An object with Uri (the package URL), Tag and AssetName.
#>
function Get-GitHubReleasePackage {
    param(
        [Parameter(Mandatory)][string]$Repository,
        [Parameter(Mandatory)][string]$Version
    )

    $Repository = $Repository.Trim('/')
    $apiUri = if ($Version -eq 'latest') {
        "https://api.github.com/repos/$Repository/releases/latest"
    }
    else {
        "https://api.github.com/repos/$Repository/releases/tags/v$($Version -replace '^[vV]', '')"
    }

    try {
        $release = Invoke-RestMethod -Uri $apiUri -Headers @{ 'User-Agent' = 'AutoCert-Deployment'; Accept = 'application/vnd.github+json' }
    }
    catch {
        $status = $_.Exception.Response.StatusCode.value__
        if ($status -eq 404) {
            throw "No GitHub release '$Version' found in $Repository. See https://github.com/$Repository/releases for the published versions."
        }
        throw "Could not read GitHub release '$Version' from $Repository ($($_.Exception.Message))."
    }

    # One package per release, always named autocert.zip, so .../releases/latest/download/autocert.zip
    # (the "Deploy to Azure" button) resolves to the newest one. autocert-v*.zip is accepted too.
    $asset = @($release.assets) | Where-Object { $_.name -eq 'autocert.zip' -or $_.name -like 'autocert-v*.zip' } | Select-Object -First 1
    if (-not $asset) {
        throw "GitHub release $($release.tag_name) in $Repository has no autocert.zip package attached."
    }

    return [pscustomobject]@{ Uri = $asset.browser_download_url; Tag = $release.tag_name; AssetName = $asset.name }
}

# Deploys Deployment/infrastructure/main.bicep given a ready-to-use appPackageUri, merging in the Enterprise
# parameter overrides when needed. Shared by every Deploy.ps1 path — they all end up needing exactly
# the same "merge params, write them to a temp file (SAS tokens contain '&', which cmd.exe mangles
# as an inline CLI argument on Windows), deploy, clean up" sequence once an appPackageUri is in hand.
# With -PreviewOnly the same parameters go to `az deployment sub what-if` instead, which prints the
# change set and deploys nothing; the function then returns $null.
function Invoke-InfrastructureDeployment {
    param(
        [Parameter(Mandatory)][string]$ParametersFile,
        [Parameter(Mandatory)][string]$AppPackageUri,
        [Parameter(Mandatory)][string]$DeploymentName,
        [Parameter(Mandatory)][string]$Location,
        [Parameter(Mandatory)][string]$MainBicepPath,
        # Where the temporary merged-parameters file is written (SAS tokens contain '&', which
        # cmd.exe mangles as an inline CLI argument on Windows). Always Deployment/.
        [Parameter(Mandatory)][string]$WorkingDirectory,
        [Parameter(Mandatory)][string]$Channel,
        [switch]$Enterprise,
        $EnterpriseSettings,
        $BotSettings,
        [switch]$PreviewOnly
    )

    $mergedParameters = Get-Content $ParametersFile -Raw | ConvertFrom-Json
    $mergedParameters.parameters.appPackageUri.value = $AppPackageUri
    # main.parameters.json has no 'channel' entry by default, same reasoning as the 'enterprise'
    # override below — Add-Member rather than direct assignment.
    $mergedParameters.parameters | Add-Member -MemberType NoteProperty -Name 'channel' -Value ([pscustomobject]@{ value = $Channel }) -Force

    if ($Enterprise) {
        # main.bicep defaults this parameter from enterprise.settings.json (with enabled = false);
        # overriding it here is what actually switches the topology on. Add-Member rather than
        # direct assignment because main.parameters.json has no 'enterprise' entry by default.
        $mergedParameters.parameters | Add-Member -MemberType NoteProperty -Name 'enterprise' -Value ([pscustomobject]@{ value = $EnterpriseSettings }) -Force

        if ($EnterpriseSettings.monitoring.logAnalyticsWorkspaceResourceId) {
            # Attach to the platform-owned workspace, same as before this deployment never creates
            # its own in this branch. Field names (createNew/existingWorkspaceResourceId) match
            # Deployment/infrastructure/main.bicep's monitoringSettingsType — placement.logAnalytics is moot here
            # since createNew is false.
            $mergedParameters.parameters | Add-Member -MemberType NoteProperty -Name 'monitoring' -Value ([pscustomobject]@{
                    value = [pscustomobject]@{
                        createNew                   = $false
                        existingWorkspaceResourceId = $EnterpriseSettings.monitoring.logAnalyticsWorkspaceResourceId
                    }
                }) -Force
        }
        else {
            # No workspace given: create a new one, the same createNew/placement mechanism a
            # standard deployment already uses (Deployment/infrastructure/main.bicep's monitoring + placement
            # parameters) — just driven by enterprise.settings.json's own monitoring.resourceGroup/
            # subscriptionId/createResourceGroup fields instead of default.settings.json's
            # placement block, so Enterprise mode stays self-contained in one settings file.
            # compute/storage/keyVault placement is passed through unchanged from
            # default.settings.json ($BotSettings.placement) — only logAnalytics is overridden.
            $mergedParameters.parameters | Add-Member -MemberType NoteProperty -Name 'monitoring' -Value ([pscustomobject]@{
                    value = [pscustomobject]@{
                        createNew                   = $true
                        existingWorkspaceResourceId = ''
                    }
                }) -Force

            $placementValue = [pscustomobject]@{
                compute      = $BotSettings.placement.compute
                storage      = $BotSettings.placement.storage
                keyVault     = $BotSettings.placement.keyVault
                logAnalytics = [pscustomobject]@{
                    resourceGroup       = $EnterpriseSettings.monitoring.resourceGroup
                    subscriptionId      = $EnterpriseSettings.monitoring.subscriptionId
                    createResourceGroup = $EnterpriseSettings.monitoring.createResourceGroup
                }
            }
            $mergedParameters.parameters | Add-Member -MemberType NoteProperty -Name 'placement' -Value ([pscustomobject]@{ value = $placementValue }) -Force
        }

        # keyVaultSkuName is NOT overridden here: Deployment/infrastructure/bot/azuredeploy.bicep now derives it
        # itself from enterprise.dataProtection.keyVaultSku whenever enterprise.enabled is true
        # (see the newKeyVault resource), so a raw `az deployment sub create` with the enterprise
        # parameter set produces the right SKU even without going through this script.

        Write-Host '==> Enterprise mode ON' -ForegroundColor Yellow
        Write-Host "    VNet:      $($EnterpriseSettings.network.vnet.name) ($($EnterpriseSettings.network.vnet.resourceGroup))" -ForegroundColor DarkGray
        $peSubnetNote = if ($EnterpriseSettings.network.privateEndpointSubnetAddressPrefix) { "private endpoints, new: $($EnterpriseSettings.network.privateEndpointSubnetAddressPrefix)" } else { 'private endpoints' }
        Write-Host "    Subnets:   $($EnterpriseSettings.network.integrationSubnetName) (integration), $($EnterpriseSettings.network.privateEndpointSubnetName) ($peSubnetNote)" -ForegroundColor DarkGray
        Write-Host "    DNS zones: $($EnterpriseSettings.privateDnsZones.mode)" -ForegroundColor DarkGray
        if ($EnterpriseSettings.monitoring.logAnalyticsWorkspaceResourceId) {
            Write-Host "    Workspace: $(Split-Path -Leaf $EnterpriseSettings.monitoring.logAnalyticsWorkspaceResourceId) (existing)" -ForegroundColor DarkGray
        }
        else {
            $workspaceRg = if ($EnterpriseSettings.monitoring.resourceGroup) { $EnterpriseSettings.monitoring.resourceGroup } else { "the bot's own resource group" }
            Write-Host "    Workspace: new, in $workspaceRg" -ForegroundColor DarkGray
        }
        Write-Host "    Easy Auth: client $($EnterpriseSettings.authentication.clientId), app roles $(if ($EnterpriseSettings.authentication.requireAppRoles) { 'enforced' } else { 'NOT enforced' })" -ForegroundColor DarkGray
    }

    $tempParametersFile = Join-Path $WorkingDirectory '.deploy-parameters.json'
    $mergedParameters | ConvertTo-Json -Depth 20 | Set-Content $tempParametersFile -Encoding utf8

    try {
        if ($PreviewOnly) {
            az deployment sub what-if `
                --name $DeploymentName `
                --location $Location `
                --template-file $MainBicepPath `
                --parameters "@$tempParametersFile"

            if ($LASTEXITCODE -ne 0) { throw 'What-if failed.' }

            return $null
        }

        $outputsJson = az deployment sub create `
            --name $DeploymentName `
            --location $Location `
            --template-file $MainBicepPath `
            --parameters "@$tempParametersFile" `
            --query 'properties.outputs' `
            -o json

        if ($LASTEXITCODE -ne 0) { throw 'Deployment failed.' }
    }
    finally {
        Remove-Item $tempParametersFile -Force -ErrorAction SilentlyContinue
    }

    return $outputsJson | ConvertFrom-Json
}
