<#
.SYNOPSIS
  Snapshots an already-running bot's live configuration back into the local
  settings files, so a later Deployment/Deploy.ps1 infrastructure upgrade doesn't
  wipe it out.

.DESCRIPTION
  Deployment/infrastructure/main.bicep declares the Function App's entire app-settings list on
  every deployment. That's fine on a first run (nothing to lose), but the
  ACME endpoint/contacts and DNS provider credentials configured later from
  the app's own Settings page live ONLY as extra app settings on the Function
  App — they are not tracked in any local file. Re-running Deployment/Deploy.ps1
  to pick up an infrastructure change (new bicep parameters, a new resource,
  etc.) would silently discard them, because it redeclares the app-settings
  list from scratch. (Routine "ship a new build" updates should use
  Deployment/Update.ps1 instead — it never touches app settings and doesn't need
  this script.)

  This script closes that gap in the other direction from Deployment/Deploy.ps1:
  it reads the Function App's CURRENT app settings straight from Azure and
  writes them back into the local settings files so they match what's really
  deployed:

  - Every "AutoCert__*" app setting that isn't one Deployment/infrastructure/bot/azuredeploy.bicep
    already declares itself (i.e. anything added later via the app's Settings
    page — ACME endpoint/contacts, the active DNS provider's fields, including
    its secrets) is written into -ParametersFile's botAdditionalAppSettings,
    replacing whatever was there before. Deployment/infrastructure/main.bicep merges this list
    into the Function App's app settings on every deploy, so the next
    Deployment/Deploy.ps1 run reapplies exactly what is live today instead of
    wiping it. -ParametersFile defaults to Deployment/settings/main.parameters.json, which
    is git-ignored — safe to hold real secret values, unlike the
    other Deployment/settings/*.json files, which describe what to deploy and are read by the
    Bicep templates at compile time.

  - The Key Vault currently in use (read from the AutoCert__KeyVaultResourceId
    app setting) is written into Deployment/settings/default.settings.json's keyVault
    section: left empty if it's the vault Deployment/infrastructure/main.bicep would create by default
    (same resource group as the Function App), or filled in with
    resourceGroup/name/subscriptionId if it's an existing vault elsewhere.

  - Deployment/settings/default.settings.json's bot.resourceGroup/bot.functionAppName are
    filled in if currently blank, so Deployment/Update.ps1 doesn't need
    -ResourceGroup/-FunctionAppName every time.

  - Deployment/settings/naming.settings.json's naming.customerPrefix/regionCode/instance/environment/suffix and
    abbreviations.functionApp (plus resourceGroups.bot) are reverse-engineered from the live
    Function App/resource group names and written back if they differ, so a later
    Deployment/Deploy.ps1 run computes the SAME names again instead of drifting (e.g. if this file
    still says environment "d" while the live app is really deployed as "p"). Skip with
    -SkipNamingSync.

  - Every DNS zone / Front Door-CDN profile / Application Gateway / Arc machine the bot's own
    managed identity already has the relevant RBAC role on (DNS Zone Contributor / CDN Profile
    Contributor / Network Contributor / Azure Connected Machine Resource Administrator), and
    every App Service site in a resource group the bot has Website Contributor on, is added to
    the corresponding Deployment/settings/*.json file's array if not already listed there (existing
    entries are never removed or modified). Arc machines also get their own managed-identity
    principalId auto-resolved. This surfaces resources that were granted access some other way
    (by hand, or by an older deploy) without ever being recorded here - which Deployment/Deploy.ps1
    would otherwise not know to re-grant on its next run. Skip with -SkipResourceDiscovery.

  Only console output is redacted (setting names, never values, are printed
  for anything other than the ACME endpoint/contacts) — the actual values
  still have to be written to -ParametersFile for the round-trip to work.

  Resolves -ResourceGroup/-FunctionAppName from
  Deployment/settings/default.settings.json's "bot" section when not passed
  explicitly, and switches the Azure CLI's active subscription first if that
  file has a non-empty subscriptionId, exactly like Deployment/Update.ps1.

.PARAMETER ResourceGroup
  Resource group containing the Function App to snapshot. Defaults to
  Deployment/settings/default.settings.json's bot.resourceGroup.

.PARAMETER FunctionAppName
  Name of the Function App to snapshot. Defaults to
  Deployment/settings/default.settings.json's bot.functionAppName.

.PARAMETER ParametersFile
  Path to the Bicep parameters JSON file for Deployment/infrastructure/main.bicep that
  botAdditionalAppSettings is written into. Defaults to
  Deployment/settings/main.parameters.json. Must already exist (created by the first
  Deployment/Deploy.ps1 run).

.PARAMETER SkipNamingSync
  Skip reverse-engineering Deployment/settings/naming.settings.json from the live
  Function App/resource group names.

.PARAMETER SkipResourceDiscovery
  Skip discovering dnsZones/appServiceSites/frontDoorProfiles/applicationGateways/arcMachines from
  the bot's own RBAC role assignments.

.EXAMPLE
  .\Deployment\Upgrade.ps1

.EXAMPLE
  .\Deployment\Upgrade.ps1 -ResourceGroup contoso-rg-bot-p -FunctionAppName contoso-func-autocert-sc-01-p

.EXAMPLE
  # Typical infrastructure-upgrade flow:
  .\Deployment\Upgrade.ps1
  .\Deployment\Deploy.ps1
#>

[CmdletBinding()]
param(
    [string]$ResourceGroup,
    [string]$FunctionAppName,
    [string]$ParametersFile = (Join-Path $PSScriptRoot 'settings/main.parameters.json'),
    [switch]$SkipNamingSync,
    [switch]$SkipResourceDiscovery
)

$ErrorActionPreference = 'Stop'

# $BicepManagedAppSettings — the app settings Deployment/infrastructure/bot/azuredeploy.bicep already
# declares itself. Anything else prefixed "AutoCert__" was added later (app's own Settings page, or
# by hand) and would otherwise be discarded by the next Deployment/Deploy.ps1 run. Shared with
# Deploy.ps1, whose guard refuses a deployment that would lose them.
. (Join-Path $PSScriptRoot 'lib/AppSettingsGuard.ps1')

# -----------------------------------------------------------------------------
# 0. Resolve settings and subscription
# -----------------------------------------------------------------------------

# Settings working copies are created from Deployment/settings/templates/ on first run (and a
# pre-1.2.0 Deployment/main.parameters.json is moved into settings/) — see lib/SettingsTemplates.ps1.
. (Join-Path $PSScriptRoot 'lib/SettingsTemplates.ps1')
$createdSettings = @(Initialize-DeploymentSettings -DeploymentRoot $PSScriptRoot)

if ($createdSettings.Count -gt 0) {
    Stop-ForSettingsReview -CreatedFiles $createdSettings
}

$settingsDir = Join-Path $PSScriptRoot 'settings'
$resourceSettingsDir = Join-Path $settingsDir 'resources'
$botSettingsPath = Join-Path $settingsDir 'default.settings.json'
$botSettings = Get-Content $botSettingsPath -Raw | ConvertFrom-Json
$appgwSettingsPath = Join-Path $resourceSettingsDir 'appgw.settings.json'
$appgwSettings = Get-Content $appgwSettingsPath -Raw | ConvertFrom-Json
$arcSettingsPath = Join-Path $resourceSettingsDir 'arc.settings.json'
$arcSettings = Get-Content $arcSettingsPath -Raw | ConvertFrom-Json
$appserviceSettingsPath = Join-Path $resourceSettingsDir 'appservice.settings.json'
$appserviceSettings = Get-Content $appserviceSettingsPath -Raw | ConvertFrom-Json
$frontdoorSettingsPath = Join-Path $resourceSettingsDir 'frontdoor.settings.json'
$frontdoorSettings = Get-Content $frontdoorSettingsPath -Raw | ConvertFrom-Json

if (-not $ResourceGroup) { $ResourceGroup = $botSettings.bot.resourceGroup }
if (-not $FunctionAppName) { $FunctionAppName = $botSettings.bot.functionAppName }

if (-not $ResourceGroup -or -not $FunctionAppName) {
    throw "ResourceGroup/FunctionAppName not set. Either pass -ResourceGroup and -FunctionAppName, or fill in the 'bot' section of Deployment/settings/default.settings.json."
}

if (-not (Test-Path $ParametersFile)) {
    throw "$ParametersFile not found. Run .\Deployment\Deploy.ps1 at least once first (it creates this file from settings/templates/main.parameters.example.json)."
}

if ($botSettings.subscriptionId) {
    Write-Host "==> Switching active subscription to $($botSettings.subscriptionId)" -ForegroundColor Cyan
    az account set --subscription $botSettings.subscriptionId
    if ($LASTEXITCODE -ne 0) { throw "Could not switch to subscription '$($botSettings.subscriptionId)' from Deployment/settings/default.settings.json." }
}

# -----------------------------------------------------------------------------
# 1. Read the Function App's current app settings
# -----------------------------------------------------------------------------

Write-Host "==> Reading current app settings from $FunctionAppName in $ResourceGroup" -ForegroundColor Cyan

$appSettingsJson = az functionapp config appsettings list --name $FunctionAppName --resource-group $ResourceGroup -o json
if ($LASTEXITCODE -ne 0) { throw "Could not read app settings for '$FunctionAppName' in resource group '$ResourceGroup'." }

$appSettings = $appSettingsJson | ConvertFrom-Json

$extraAppSettings = @(
    $appSettings |
        Where-Object { $_.name.StartsWith('AutoCert__', [StringComparison]::Ordinal) } |
        Where-Object { $BicepManagedAppSettings -notcontains $_.name } |
        ForEach-Object { [ordered]@{ name = $_.name; value = $_.value } }
)

Write-Host "    Found $($extraAppSettings.Count) app-managed setting(s) not declared by Deployment/infrastructure/bot/azuredeploy.bicep:" -ForegroundColor DarkGray
foreach ($setting in $extraAppSettings) {
    if ($setting.name -in @('AutoCert__Endpoint', 'AutoCert__Contacts')) {
        Write-Host "      $($setting.name) = $($setting.value)" -ForegroundColor DarkGray
    }
    else {
        Write-Host "      $($setting.name) = (value captured, not shown)" -ForegroundColor DarkGray
    }
}

# -----------------------------------------------------------------------------
# 2. Write botAdditionalAppSettings into -ParametersFile
# -----------------------------------------------------------------------------

$parameters = Get-Content $ParametersFile -Raw | ConvertFrom-Json

if (-not $parameters.parameters.botAdditionalAppSettings) {
    $parameters.parameters | Add-Member -MemberType NoteProperty -Name 'botAdditionalAppSettings' -Value ([pscustomobject]@{ value = @() })
}
$parameters.parameters.botAdditionalAppSettings.value = @($extraAppSettings)

$parameters | ConvertTo-Json -Depth 20 | Set-Content $ParametersFile -Encoding utf8
Write-Host "==> Wrote $($extraAppSettings.Count) setting(s) into $ParametersFile's botAdditionalAppSettings" -ForegroundColor Green

# -----------------------------------------------------------------------------
# 3. Snapshot the Key Vault reference into Deployment/settings/default.settings.json
# -----------------------------------------------------------------------------

$keyVaultResourceIdSetting = $appSettings | Where-Object { $_.name -eq 'AutoCert__KeyVaultResourceId' } | Select-Object -First 1
$settingsChanged = $false
$appgwSettingsChanged = $false
$arcSettingsChanged = $false
$appserviceSettingsChanged = $false
$frontdoorSettingsChanged = $false

if ($keyVaultResourceIdSetting -and $keyVaultResourceIdSetting.value) {
    # /subscriptions/<sub>/resourceGroups/<rg>/providers/Microsoft.KeyVault/vaults/<name>
    $parts = $keyVaultResourceIdSetting.value -split '/'
    $vaultSubscriptionId = $parts[2]
    $vaultResourceGroup = $parts[4]
    $vaultName = $parts[8]

    if ($vaultResourceGroup -ieq $ResourceGroup) {
        # Same resource group as the Function App: this is the vault Deployment/infrastructure/main.bicep creates
        # by default. Leave Deployment/settings/default.settings.json's keyVault empty (its documented default).
        if ($botSettings.keyVault.resourceGroup -or $botSettings.keyVault.name -or $botSettings.keyVault.subscriptionId) {
            $botSettings.keyVault.resourceGroup = ''
            $botSettings.keyVault.name = ''
            $botSettings.keyVault.subscriptionId = ''
            $settingsChanged = $true
        }
    }
    else {
        $currentSubscriptionId = az account show --query id -o tsv
        $subscriptionIdIfDifferent = ($vaultSubscriptionId -ieq $currentSubscriptionId) ? '' : $vaultSubscriptionId

        if ($botSettings.keyVault.resourceGroup -cne $vaultResourceGroup -or
            $botSettings.keyVault.name -cne $vaultName -or
            $botSettings.keyVault.subscriptionId -cne $subscriptionIdIfDifferent) {
            $botSettings.keyVault.resourceGroup = $vaultResourceGroup
            $botSettings.keyVault.name = $vaultName
            $botSettings.keyVault.subscriptionId = $subscriptionIdIfDifferent
            $settingsChanged = $true
        }
    }
}

# -----------------------------------------------------------------------------
# 4. Backfill Deployment/settings/default.settings.json's bot section if it was blank
# -----------------------------------------------------------------------------

if (-not $botSettings.bot.resourceGroup) { $botSettings.bot.resourceGroup = $ResourceGroup; $settingsChanged = $true }
if (-not $botSettings.bot.functionAppName) { $botSettings.bot.functionAppName = $FunctionAppName; $settingsChanged = $true }

# -----------------------------------------------------------------------------
# 5. Snapshot Deployment/settings/naming.settings.json from the live Function App / resource group names
# -----------------------------------------------------------------------------
# Deployment/settings/naming.settings.json controls how NEW resource names are BUILT - if it's out of sync with what's
# actually deployed (e.g. it still says environment "d" while the live app is really the "p" one),
# the next Deployment/Deploy.ps1 run would compute different names than what's live. Reverse-engineer
# what we can from the live names instead of requiring the customer to edit this file by hand.

if ($SkipNamingSync) {
    Write-Host "==> Skipping Deployment/settings/naming.settings.json sync (-SkipNamingSync)" -ForegroundColor DarkGray
}
else {
    $namingSettingsPath = Join-Path $settingsDir 'naming.settings.json'
    $namingSettings = Get-Content $namingSettingsPath -Raw | ConvertFrom-Json
    $namingChanged = $false

    $separator = $namingSettings.naming.separator
    $expectedWorkload = $namingSettings.naming.workload
    $functionAppParts = $FunctionAppName -split [regex]::Escape($separator)
    $workloadIndex = [Array]::IndexOf($functionAppParts, $expectedWorkload)

    if ($workloadIndex -lt 2 -or ($functionAppParts.Count - $workloadIndex) -lt 4) {
        Write-Host "==> Could not parse '$FunctionAppName' against Deployment/settings/naming.settings.json's workload token ('$expectedWorkload') - skipping Deployment/settings/naming.settings.json sync. Expected pattern: <customerPrefix>-<abbreviation>-$expectedWorkload-<regionCode>-<instance>-<environment>[-<suffix>]." -ForegroundColor DarkYellow
    }
    else {
        $customerPrefix = $functionAppParts[0]
        $functionAppAbbreviation = $functionAppParts[1]
        $regionCode = $functionAppParts[$workloadIndex + 1]
        $instance = $functionAppParts[$workloadIndex + 2]
        $environment = $functionAppParts[$workloadIndex + 3]
        $suffixStartIndex = $workloadIndex + 4
        $suffix = if ($suffixStartIndex -le ($functionAppParts.Count - 1)) { ($functionAppParts[$suffixStartIndex..($functionAppParts.Count - 1)]) -join $separator } else { '' }

        if ($namingSettings.naming.customerPrefix -cne $customerPrefix) { $namingSettings.naming.customerPrefix = $customerPrefix; $namingChanged = $true }
        if ($namingSettings.naming.regionCode -cne $regionCode) { $namingSettings.naming.regionCode = $regionCode; $namingChanged = $true }
        if ($namingSettings.naming.instance -cne $instance) { $namingSettings.naming.instance = $instance; $namingChanged = $true }
        if ($namingSettings.naming.environment -cne $environment) { $namingSettings.naming.environment = $environment; $namingChanged = $true }
        if ($namingSettings.naming.suffix -cne $suffix) { $namingSettings.naming.suffix = $suffix; $namingChanged = $true }
        if ($namingSettings.abbreviations.functionApp -cne $functionAppAbbreviation) { $namingSettings.abbreviations.functionApp = $functionAppAbbreviation; $namingChanged = $true }

        # Cross-check (informational only) against the resource group name:
        # <customerPrefix>-rg-<purpose>[-<instance>]-<environment>. The instance token is there only
        # for instances other than 01 (see main.bicep's instanceToken) and is not part of <purpose>.
        $rgParts = $ResourceGroup -split [regex]::Escape($separator)
        if ($instance -ne '01' -and $rgParts.Count -ge 5 -and $rgParts[-2] -ceq $instance) {
            $rgParts = @($rgParts[0..($rgParts.Count - 3)]) + $rgParts[-1]
        }
        if ($rgParts.Count -ge 4 -and $rgParts[1] -eq 'rg') {
            $rgPurpose = $rgParts[2..($rgParts.Count - 2)] -join $separator
            $rgEnvironment = $rgParts[-1]
            if ($namingSettings.resourceGroups.bot -cne $rgPurpose) { $namingSettings.resourceGroups.bot = $rgPurpose; $namingChanged = $true }
            if ($rgEnvironment -cne $environment) {
                Write-Host "    Note: resource group '$ResourceGroup' environment token ('$rgEnvironment') doesn't match the Function App's ('$environment') - Deployment/settings/naming.settings.json's environment was set from the Function App name." -ForegroundColor DarkYellow
            }
        }

        if ($namingChanged) {
            $namingSettings | ConvertTo-Json -Depth 20 | Set-Content $namingSettingsPath -Encoding utf8
            Write-Host "==> Updated Deployment/settings/naming.settings.json (customerPrefix/regionCode/instance/environment/suffix/abbreviations.functionApp/resourceGroups.bot) to match '$FunctionAppName'" -ForegroundColor Green
        }
        else {
            Write-Host "==> Deployment/settings/naming.settings.json already matches '$FunctionAppName'; no changes needed" -ForegroundColor DarkGray
        }
    }
}

# -----------------------------------------------------------------------------
# 6. Discover resources the bot's identity already has RBAC access to
# -----------------------------------------------------------------------------
# dnsZones (in default.settings.json) / appServiceSites (appservice.settings.json) /
# frontDoorProfiles (frontdoor.settings.json) / applicationGateways (appgw.settings.json) /
# arcMachines (arc.settings.json) drive the RBAC grants Deployment/Deploy.ps1 hands out (see each
# file's own comments) - if a resource was granted access some other way (manually, or via an
# older deploy) without being added to the relevant file, the NEXT Deployment/Deploy.ps1 run wouldn't
# know to re-grant it. Cross-check the bot's own role assignments against what's already listed
# and add anything missing - never removes existing entries.

if ($SkipResourceDiscovery) {
    Write-Host "==> Skipping RBAC-based resource discovery (-SkipResourceDiscovery)" -ForegroundColor DarkGray
}
else {
    Write-Host "==> Discovering resources the bot's identity already has access to (RBAC role assignments)" -ForegroundColor Cyan

    $principalId = az functionapp identity show --name $FunctionAppName --resource-group $ResourceGroup --query principalId -o tsv 2>$null

    if (-not $principalId) {
        Write-Host "    Skipped: could not resolve the Function App's managed identity principal id (system-assigned identity not enabled?)." -ForegroundColor DarkYellow
    }
    else {
        $roleAssignmentsJson = az role assignment list --assignee $principalId --all -o json 2>$null
        if ($LASTEXITCODE -ne 0 -or -not $roleAssignmentsJson) {
            Write-Host "    Skipped: could not list role assignments for principal '$principalId' (insufficient permissions to read RBAC?)." -ForegroundColor DarkYellow
        }
        else {
            $roleAssignments = @($roleAssignmentsJson | ConvertFrom-Json)
            $currentSubscriptionIdForRbac = az account show --query id -o tsv

            function ConvertFrom-ResourceScope {
                param([string]$Scope)
                $scopeParts = $Scope -split '/'
                [pscustomobject]@{
                    SubscriptionId       = if ($scopeParts.Count -gt 2) { $scopeParts[2] } else { $null }
                    ResourceGroup        = if ($scopeParts.Count -gt 4) { $scopeParts[4] } else { $null }
                    Name                 = if ($scopeParts.Count -gt 8) { $scopeParts[-1] } else { $null }
                    IsResourceGroupScope = ($scopeParts.Count -eq 5)
                }
            }

            function Add-DiscoveredEntries {
                param(
                    [string]$Label,
                    [array]$ExistingEntries,
                    [array]$Discovered
                )

                $toAdd = [System.Collections.Generic.List[object]]::new()
                foreach ($candidate in $Discovered) {
                    $isKnown = $false
                    foreach ($existing in $ExistingEntries) {
                        if ($existing.resourceGroup -ieq $candidate.ResourceGroup -and $existing.name -ieq $candidate.Name) {
                            $isKnown = $true
                            break
                        }
                    }
                    if (-not $isKnown) {
                        $entry = [ordered]@{ resourceGroup = $candidate.ResourceGroup; name = $candidate.Name }
                        if ($candidate.SubscriptionId -and $candidate.SubscriptionId -ine $currentSubscriptionIdForRbac) {
                            $entry.subscriptionId = $candidate.SubscriptionId
                        }
                        $toAdd.Add([pscustomobject]$entry)
                        Write-Host "    + $Label`: $($candidate.ResourceGroup)/$($candidate.Name) (discovered via RBAC, not yet in Deployment/settings/default.settings.json)" -ForegroundColor Green
                    }
                }
                return $toAdd
            }

            # -- DNS zones (DNS Zone Contributor, scoped directly to the zone) --
            $dnsCandidates = @(
                $roleAssignments | Where-Object { $_.roleDefinitionName -eq 'DNS Zone Contributor' } |
                    ForEach-Object { ConvertFrom-ResourceScope $_.scope } | Where-Object { $_.Name }
            )
            $newDnsZones = Add-DiscoveredEntries -Label 'DNS zone' -ExistingEntries $botSettings.dnsZones -Discovered $dnsCandidates
            if ($newDnsZones.Count -gt 0) {
                $botSettings.dnsZones = @($botSettings.dnsZones) + $newDnsZones
                $settingsChanged = $true
            }

            # -- Front Door / CDN profiles (CDN Profile Contributor, scoped directly to the profile) --
            $frontDoorCandidates = @(
                $roleAssignments | Where-Object { $_.roleDefinitionName -eq 'CDN Profile Contributor' } |
                    ForEach-Object { ConvertFrom-ResourceScope $_.scope } | Where-Object { $_.Name }
            )
            $newFrontDoorProfiles = Add-DiscoveredEntries -Label 'Front Door/CDN profile' -ExistingEntries $frontdoorSettings.frontDoorProfiles -Discovered $frontDoorCandidates
            if ($newFrontDoorProfiles.Count -gt 0) {
                $frontdoorSettings.frontDoorProfiles = @($frontdoorSettings.frontDoorProfiles) + $newFrontDoorProfiles
                $frontdoorSettingsChanged = $true
            }

            # -- Application Gateways (Network Contributor, scoped directly to the gateway) --
            # NOTE: Network Contributor is a broad role also used for many other network resources -
            # only role assignments scoped directly to a Microsoft.Network/applicationGateways resource
            # (not the resource group) are treated as candidates here, to avoid false positives.
            $applicationGatewayCandidates = @(
                $roleAssignments | Where-Object { $_.roleDefinitionName -eq 'Network Contributor' -and $_.scope -match '/providers/Microsoft\.Network/applicationGateways/' } |
                    ForEach-Object { ConvertFrom-ResourceScope $_.scope } | Where-Object { $_.Name }
            )
            $newApplicationGateways = Add-DiscoveredEntries -Label 'Application Gateway' -ExistingEntries $appgwSettings.applicationGateways -Discovered $applicationGatewayCandidates
            if ($newApplicationGateways.Count -gt 0) {
                $appgwSettings.applicationGateways = @($appgwSettings.applicationGateways) + $newApplicationGateways
                $appgwSettingsChanged = $true
            }

            # -- Arc machines (Azure Connected Machine Resource Administrator, scoped directly to the machine) --
            # Also auto-resolves each new machine's own managed-identity principalId (normally a manual
            # `az connectedmachine show` step - see Deployment/settings/resources/arc.settings.json's _arcMachines_comment).
            $arcCandidates = @(
                $roleAssignments | Where-Object { $_.roleDefinitionName -eq 'Azure Connected Machine Resource Administrator' } |
                    ForEach-Object { ConvertFrom-ResourceScope $_.scope } | Where-Object { $_.Name }
            )
            $newArcMachines = Add-DiscoveredEntries -Label 'Arc machine' -ExistingEntries $arcSettings.arcMachines -Discovered $arcCandidates
            if ($newArcMachines.Count -gt 0) {
                foreach ($machine in $newArcMachines) {
                    $machinePrincipalId = az connectedmachine show --resource-group $machine.resourceGroup --name $machine.name --query identity.principalId -o tsv 2>$null
                    if ($machinePrincipalId) {
                        $machine | Add-Member -MemberType NoteProperty -Name 'principalId' -Value $machinePrincipalId
                    }
                    else {
                        Write-Host "      (could not auto-resolve principalId for $($machine.resourceGroup)/$($machine.name) - fill it in manually, see Deployment/settings/resources/arc.settings.json's _arcMachines_comment)" -ForegroundColor DarkYellow
                    }
                }
                $arcSettings.arcMachines = @($arcSettings.arcMachines) + $newArcMachines
                $arcSettingsChanged = $true
            }

            # -- App Service sites (Website Contributor - granted at the whole RESOURCE GROUP, not a
            # specific site, see Deployment/settings/resources/appservice.settings.json's _appServiceSites_comment - so every
            # site in a granted resource group is listed as a candidate; review before deploying if that
            # group also hosts sites this bot shouldn't manage.) --
            $webAppResourceGroupScopes = @(
                $roleAssignments | Where-Object { $_.roleDefinitionName -eq 'Website Contributor' } |
                    ForEach-Object { ConvertFrom-ResourceScope $_.scope } | Where-Object { $_.IsResourceGroupScope }
            )
            $appServiceCandidates = [System.Collections.Generic.List[object]]::new()
            foreach ($rgScope in $webAppResourceGroupScopes) {
                $siteNamesJson = az webapp list --resource-group $rgScope.ResourceGroup --query "[].name" -o json 2>$null
                if ($LASTEXITCODE -eq 0 -and $siteNamesJson) {
                    foreach ($siteName in @($siteNamesJson | ConvertFrom-Json)) {
                        $appServiceCandidates.Add([pscustomobject]@{ ResourceGroup = $rgScope.ResourceGroup; Name = $siteName; SubscriptionId = $rgScope.SubscriptionId })
                    }
                }
            }
            $newAppServiceSites = Add-DiscoveredEntries -Label 'App Service site' -ExistingEntries $appserviceSettings.appServiceSites -Discovered $appServiceCandidates
            if ($newAppServiceSites.Count -gt 0) {
                $appserviceSettings.appServiceSites = @($appserviceSettings.appServiceSites) + $newAppServiceSites
                $appserviceSettingsChanged = $true
            }

            if ($newDnsZones.Count -eq 0 -and $newFrontDoorProfiles.Count -eq 0 -and $newApplicationGateways.Count -eq 0 -and $newArcMachines.Count -eq 0 -and $newAppServiceSites.Count -eq 0) {
                Write-Host "    No new resources discovered beyond what's already in the Deployment/settings/*.json files." -ForegroundColor DarkGray
            }
        }
    }
}

if ($settingsChanged) {
    $botSettings | ConvertTo-Json -Depth 20 | Set-Content $botSettingsPath -Encoding utf8
    Write-Host "==> Updated Deployment/settings/default.settings.json (bot/keyVault/dnsZones sections)" -ForegroundColor Green
}
else {
    Write-Host "==> Deployment/settings/default.settings.json already matches; no changes needed" -ForegroundColor DarkGray
}

if ($appgwSettingsChanged) {
    $appgwSettings | ConvertTo-Json -Depth 20 | Set-Content $appgwSettingsPath -Encoding utf8
    Write-Host "==> Updated Deployment/settings/resources/appgw.settings.json (applicationGateways section)" -ForegroundColor Green
}

if ($arcSettingsChanged) {
    $arcSettings | ConvertTo-Json -Depth 20 | Set-Content $arcSettingsPath -Encoding utf8
    Write-Host "==> Updated Deployment/settings/resources/arc.settings.json (arcMachines section)" -ForegroundColor Green
}

if ($appserviceSettingsChanged) {
    $appserviceSettings | ConvertTo-Json -Depth 20 | Set-Content $appserviceSettingsPath -Encoding utf8
    Write-Host "==> Updated Deployment/settings/resources/appservice.settings.json (appServiceSites section)" -ForegroundColor Green
}

if ($frontdoorSettingsChanged) {
    $frontdoorSettings | ConvertTo-Json -Depth 20 | Set-Content $frontdoorSettingsPath -Encoding utf8
    Write-Host "==> Updated Deployment/settings/resources/frontdoor.settings.json (frontDoorProfiles section)" -ForegroundColor Green
}

Write-Host ''
Write-Host "Done. Local settings now match what's live on '$FunctionAppName'. Safe to run .\Deployment\Deploy.ps1 for an infrastructure upgrade." -ForegroundColor Green
