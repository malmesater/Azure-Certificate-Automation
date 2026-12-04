<#
.SYNOPSIS
  Placement-block validation (Deployment/settings/default.settings.json's `placement`) for
  Deployment/Deploy.ps1.

.DESCRIPTION
  Dot-sourced by Deploy.ps1. Placement is not an Enterprise-only feature, so these run in both
  modes: the file-only shape checks before any Azure call, and the resource-group existence
  lookups once the subscription context is set.
#>

function Assert-PlacementSettings {
    param(
        $Placement,
        [string]$Path
    )

    $problems = New-Object System.Collections.Generic.List[string]

    foreach ($componentName in @('compute', 'storage', 'keyVault', 'logAnalytics')) {
        $component = $Placement.$componentName
        if (-not $component) { continue }

        if ($component.subscriptionId -and -not (Test-IsGuid $component.subscriptionId)) {
            $problems.Add("placement.$componentName.subscriptionId is not a GUID: '$($component.subscriptionId)'.")
        }
    }

    if ($problems.Count -gt 0) {
        $detail = ($problems | ForEach-Object { "  - $_" }) -join [Environment]::NewLine
        throw @"
'$Path' has $($problems.Count) placement setting(s) that need fixing:

$detail

Nothing has been deployed.
"@
    }
}

# Resolves one component's effective createResourceGroup the same way Deployment/infrastructure/main.bicep does:
# an explicit true/false on the component wins, otherwise it inherits the top-level
# createResourceGroups parameter.
function Resolve-PlacementCreateResourceGroup {
    param(
        $Component,
        [bool]$CreateResourceGroups
    )

    if ($Component -and $Component.PSObject.Properties.Match('createResourceGroup').Count -gt 0 -and $null -ne $Component.createResourceGroup) {
        return [bool]$Component.createResourceGroup
    }

    return $CreateResourceGroups
}

function Assert-PlacementPreflight {
    param(
        $Placement,
        [bool]$CreateResourceGroups
    )

    Write-Host '==> Placement pre-flight checks' -ForegroundColor Cyan

    $checkedAny = $false

    foreach ($componentName in @('compute', 'storage', 'keyVault', 'logAnalytics')) {
        $component = $Placement.$componentName
        if (-not $component -or -not $component.resourceGroup) { continue }

        $effectiveCreate = Resolve-PlacementCreateResourceGroup -Component $component -CreateResourceGroups $CreateResourceGroups
        if ($effectiveCreate) { continue }

        $checkedAny = $true
        $subscriptionArgs = @()
        if ($component.subscriptionId) { $subscriptionArgs = @('--subscription', $component.subscriptionId) }

        az group show --name $component.resourceGroup -o none @subscriptionArgs 2>$null
        if ($LASTEXITCODE -ne 0) {
            $whereText = if ($component.subscriptionId) { " in subscription '$($component.subscriptionId)'" } else { '' }
            throw "placement.$componentName.resourceGroup '$($component.resourceGroup)' was not found$whereText, and placement.$componentName.createResourceGroup resolves to false. Either create the resource group first, or set placement.$componentName.createResourceGroup to true so this deployment creates it."
        }

        Write-Host "    placement.$componentName resource group '$($component.resourceGroup)' found." -ForegroundColor DarkGray
    }

    if (-not $checkedAny) {
        Write-Host '    No pre-existing placement resource groups to check (placement left at its default, or every component creates its own).' -ForegroundColor DarkGray
    }
}
