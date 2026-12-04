<#
.SYNOPSIS
  Keeps Deployment/Deploy.ps1 from silently wiping settings that were configured from the app's own
  Settings page.

.DESCRIPTION
  Dot-sourced by Deploy.ps1 and Upgrade.ps1. Deployment/infrastructure/main.bicep declares the
  Function App's entire app-settings list on every deployment, so any "AutoCert__*" setting that
  Bicep does not declare itself — ACME endpoint/contacts, DNS provider credentials, service desk
  targets and their tokens, ... — survives a redeploy only if it is listed in main.parameters.json's
  botAdditionalAppSettings. Upgrade.ps1 writes that list from the live app; Deploy.ps1 uses the
  same definitions below to refuse a deployment that would lose or roll back any of them.
#>

# App settings Deployment/infrastructure/bot/azuredeploy.bicep already declares itself. Anything
# else prefixed "AutoCert__" was added later (app's own Settings page, or by hand).
$BicepManagedAppSettings = @(
    'AutoCert__VaultBaseUrl'
    'AutoCert__KeyVaultResourceId'
    'AutoCert__Environment'
    'AutoCert__SelfResourceId'
    'AutoCert__ManagedIdentityClientId'
    'AutoCert__Release__StorageAccountName'
    'AutoCert__Release__ContainerName'
    'AutoCert__Release__Channel'
    'AutoCert__Release__GitHubRepository'
    'AutoCert__Distribution__Registry__TableServiceUri'
    'AutoCert__Distribution__Registry__TableName'
    'AutoCert__EntraReaderApp__TenantId'
    'AutoCert__EntraReaderApp__ApplicationId'
    'AutoCert__EntraSubTenant__TenantId'
    'AutoCert__EntraSubTenant__ApplicationId'
    'AutoCert__EntraSubTenant__DisplayName'
    'AutoCert__Entra__Registry__TableServiceUri'
    'AutoCert__Entra__Registry__TableName'
    'AutoCert__ManagedKeyVaultsJson'
    'AutoCert__ComplianceReporting__DataCollectionEndpoint'
    'AutoCert__ComplianceReporting__DataCollectionRuleId'
    'AutoCert__ComplianceReporting__StreamName'
    'AutoCert__RequireAppRoles'
)

<#
.SYNOPSIS
  The live Function App's app-managed settings (AutoCert__* not declared by Bicep), as name/value
  pairs — or $null when the Function App does not exist (yet).
#>
function Get-AppManagedAppSettings {
    param(
        [Parameter(Mandatory)][string]$ResourceGroup,
        [Parameter(Mandatory)][string]$FunctionAppName
    )

    az functionapp show --name $FunctionAppName --resource-group $ResourceGroup --query id -o tsv 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) { return $null }

    $appSettingsJson = az functionapp config appsettings list --name $FunctionAppName --resource-group $ResourceGroup -o json
    if ($LASTEXITCODE -ne 0) { throw "Could not read app settings for '$FunctionAppName' in resource group '$ResourceGroup'." }

    # The leading comma keeps an empty result an (empty) array rather than $null, which is reserved
    # for "no such Function App".
    return , @(
        $appSettingsJson | ConvertFrom-Json |
            Where-Object { $_.name.StartsWith('AutoCert__', [StringComparison]::Ordinal) } |
            Where-Object { $BicepManagedAppSettings -notcontains $_.name } |
            ForEach-Object { [ordered]@{ name = $_.name; value = $_.value } }
    )
}

<#
.SYNOPSIS
  The Function App a redeploy would land on, if one has been deployed before — or $null.
.DESCRIPTION
  default.settings.json's bot section when it is filled in (Upgrade.ps1 fills it), otherwise the
  outputs of the most recent successful Deploy.ps1 run in the active subscription.
#>
function Resolve-ExistingBotFunctionApp {
    param($BotSettings)

    if ($BotSettings.bot.resourceGroup -and $BotSettings.bot.functionAppName) {
        return [pscustomobject]@{ ResourceGroup = $BotSettings.bot.resourceGroup; Name = $BotSettings.bot.functionAppName }
    }

    # Filtered and sorted here rather than in a JMESPath --query: '&&' and '&' inside the query
    # are exactly what cmd.exe (az.cmd on Windows) is prone to mangling.
    $deploymentsJson = az deployment sub list --query "[?starts_with(name, 'autocert-')]" -o json 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $deploymentsJson) { return $null }

    $latest = @($deploymentsJson | ConvertFrom-Json) |
        Where-Object { $_.properties.provisioningState -eq 'Succeeded' -and $_.properties.outputs.functionAppName.value } |
        Sort-Object { [datetime]$_.properties.timestamp } |
        Select-Object -Last 1

    if (-not $latest) { return $null }

    return [pscustomobject]@{
        ResourceGroup = $latest.properties.outputs.computeResourceGroupName.value
        Name          = $latest.properties.outputs.functionAppName.value
    }
}

<#
.SYNOPSIS
  Stops a deployment that would delete or roll back app settings configured from the web UI.
.DESCRIPTION
  Compares the live app-managed settings with -ParametersFile's botAdditionalAppSettings. A live
  setting missing from the file would be deleted by the deployment; one whose value differs would
  be reverted to the file's (older) value. Either way the fix is the same: run Upgrade.ps1 first,
  which captures the live values into the file. Names only are ever printed — values may be secrets.

  Settings present in the file but no longer live (removed from the web UI since the last
  Upgrade.ps1) would be re-added; that is reported but does not stop the deployment.
#>
function Assert-AppSettingsPreserved {
    param(
        [Parameter(Mandatory)][string]$ParametersFile,
        [Parameter(Mandatory)][string]$ResourceGroup,
        [Parameter(Mandatory)][string]$FunctionAppName,
        # Report instead of failing (what-if runs).
        [switch]$WarnOnly
    )

    Write-Host "==> Checking $FunctionAppName for settings configured from the web UI" -ForegroundColor Cyan

    $live = Get-AppManagedAppSettings -ResourceGroup $ResourceGroup -FunctionAppName $FunctionAppName

    if ($null -eq $live) {
        Write-Host '    Not deployed yet — nothing to preserve.' -ForegroundColor DarkGray
        return
    }

    $parameters = Get-Content $ParametersFile -Raw | ConvertFrom-Json
    $declared = @{}
    foreach ($setting in @($parameters.parameters.botAdditionalAppSettings.value | Where-Object { $_ })) {
        $declared[$setting.name] = [string]$setting.value
    }

    $lost = @($live | Where-Object { -not $declared.ContainsKey($_.name) } | ForEach-Object { $_.name })
    $reverted = @($live | Where-Object { $declared.ContainsKey($_.name) -and $declared[$_.name] -cne [string]$_.value } | ForEach-Object { $_.name })
    $liveNames = @($live | ForEach-Object { $_.name })
    $readded = @($declared.Keys | Where-Object { $liveNames -notcontains $_ } | Sort-Object)

    if ($readded.Count -gt 0) {
        Write-Warning "These settings are in $(Split-Path -Leaf $ParametersFile)'s botAdditionalAppSettings but no longer on $FunctionAppName, and this deployment would add them back: $($readded -join ', '). Run .\Deployment\Upgrade.ps1 first if they were removed on purpose."
    }

    if ($lost.Count -eq 0 -and $reverted.Count -eq 0) {
        $summary = if (@($live).Count -eq 0) { 'No web UI settings to preserve.' } else { "All $(@($live).Count) web UI setting(s) are captured in $(Split-Path -Leaf $ParametersFile)." }
        Write-Host "    $summary" -ForegroundColor DarkGray
        return
    }

    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add("This deployment would change settings configured from $FunctionAppName's web UI:")
    if ($lost.Count -gt 0) { $lines.Add("  deleted:  $($lost -join ', ')") }
    if ($reverted.Count -gt 0) { $lines.Add("  reverted to an older value:  $($reverted -join ', ')") }
    $lines.Add('Run .\Deployment\Upgrade.ps1 first — it captures them into main.parameters.json so they survive — then deploy again.')
    $message = $lines -join [Environment]::NewLine

    if ($WarnOnly) {
        Write-Warning $message
        return
    }

    throw "$message$([Environment]::NewLine)(Or pass -SkipAppSettingsCheck to deploy anyway and lose them.)"
}
