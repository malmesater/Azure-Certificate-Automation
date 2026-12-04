# Shared first-run handling for the files under Deployment/settings/.
#
# Every setting ships as a tracked "<name>.example.json" template in Deployment/settings/templates/
# (same folder layout as settings/ itself). The file the scripts and the Bicep templates actually
# read is the git-ignored "<name>.json" in Deployment/settings/, so your real
# subscription ids, names and resource lists never end up in a commit and a `git pull` never
# overwrites them. This is the same pattern main.parameters.json has always used.
#
# Dot-sourced by Deployment/Deploy.ps1, Update.ps1, Upgrade.ps1, Pre-install.ps1 and by
# Development/Release.ps1 / Upload.ps1 (which read release.settings.json).

<#
.SYNOPSIS
    Creates every missing working copy under Deployment/settings/ from its template in
    Deployment/settings/templates/.
.DESCRIPTION
    Also moves a pre-1.2.0 Deployment/main.parameters.json into settings/ first, so an existing
    deployment keeps its parameters instead of being handed a fresh template.

    Existing files are never touched — a template added by a later version is copied in the next
    time this runs, and everything you have already edited stays as it is.
.PARAMETER DeploymentRoot
    The Deployment/ folder (the folder that contains settings/).
.OUTPUTS
    The paths of the files that were just created, relative to DeploymentRoot. Wrap the call in
    @() — an empty result means every working copy already existed.
#>
function Initialize-DeploymentSettings {
    [CmdletBinding()]
    [OutputType([string[]])]
    param(
        [Parameter(Mandatory)]
        [string]$DeploymentRoot
    )

    # Windows PowerShell 5.1 has no [IO.Path]::GetRelativePath, so the relative path is cut by hand.
    $DeploymentRoot = (Resolve-Path $DeploymentRoot).Path.TrimEnd('\', '/')
    $settingsDir = Join-Path $DeploymentRoot 'settings'
    $templatesDir = Join-Path $settingsDir 'templates'

    $legacyParameters = Join-Path $DeploymentRoot 'main.parameters.json'
    $parameters = Join-Path $settingsDir 'main.parameters.json'

    if ((Test-Path $legacyParameters) -and -not (Test-Path $parameters)) {
        Move-Item -Path $legacyParameters -Destination $parameters
        Write-Host 'Moved Deployment/main.parameters.json to Deployment/settings/main.parameters.json.' -ForegroundColor Yellow
    }

    $created = @()

    foreach ($example in Get-ChildItem -Path $templatesDir -Filter '*.example.json' -Recurse -File) {
        # templates/resources/vm.settings.example.json -> settings/resources/vm.settings.json
        $relative = $example.FullName.Substring($templatesDir.Length + 1) -replace '\.example\.json$', '.json'
        $target = Join-Path $settingsDir $relative

        if (Test-Path $target) {
            continue
        }

        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
        Copy-Item -Path $example.FullName -Destination $target
        $created += $target.Substring($DeploymentRoot.Length + 1).Replace('\', '/')
    }

    return $created
}

<#
.SYNOPSIS
    Tells the operator which settings files were just created, and stops the script.
.DESCRIPTION
    The copies still hold the template's placeholder values (naming prefix, empty subscription and
    resource names, ...), so continuing straight away would deploy with values nobody reviewed.
    Call this right after Initialize-DeploymentSettings when the script should not carry on.
#>
function Stop-ForSettingsReview {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string[]]$CreatedFiles
    )

    Write-Host 'First run: created your settings from the templates (these files are git-ignored):' -ForegroundColor Yellow
    foreach ($file in $CreatedFiles) {
        Write-Host "  Deployment/$file" -ForegroundColor Yellow
    }
    Write-Host 'Review and fill them in (subscription, naming, resources, Key Vault/monitoring targets), then re-run this script. ACME endpoint/contacts and DNS provider are configured from the app''s Settings page after first deploy.' -ForegroundColor Yellow
    exit 1
}
