<#
.SYNOPSIS
  Recompiles the committed ARM JSON next to each Bicep template, from the settings TEMPLATES
  rather than your own settings, or with -Check verifies they are already up to date.

.DESCRIPTION
  The Bicep templates read Deployment/settings/*.json at compile time (loadJsonContent), and those
  files hold your real subscription ids and resource names. Compiling in place with
  `az bicep build` would therefore bake your own environment into the committed main.json /
  azuredeploy.json. This script compiles a throwaway copy of Deployment/infrastructure/ instead,
  whose settings/ are fresh copies of Deployment/settings/templates/ — exactly what a clean clone
  gets on its first run — so the committed JSON never carries anybody's environment.

  It also means the templates build at all in a clean clone (or CI), where Deployment/settings/
  holds nothing but templates/.

  Every *.bicep that has a sibling *.json is compiled. Without -Check the compiled output is
  written over the committed JSON; with -Check nothing is written, and the script fails if any
  committed JSON differs from what its Bicep compiles to (ignoring the Bicep version and template
  hash, which only record which compiler produced the file).

.PARAMETER Check
  Verify instead of write. Exits non-zero, naming each stale file, when one is out of date.

.EXAMPLE
  .\Deployment\tools\Build-ArmTemplates.ps1

.EXAMPLE
  .\Deployment\tools\Build-ArmTemplates.ps1 -Check
#>

[CmdletBinding()]
param(
    [switch]$Check
)

$ErrorActionPreference = 'Stop'

$deploymentRoot = Split-Path -Parent $PSScriptRoot
$infrastructureDir = Join-Path $deploymentRoot 'infrastructure'

. (Join-Path $deploymentRoot 'lib/SettingsTemplates.ps1')

$workRoot = Join-Path ([IO.Path]::GetTempPath()) "autocert-armbuild-$([guid]::NewGuid().ToString('n'))"

# Lines that only say which compiler produced the file — they differ between Bicep versions even
# when the template itself is identical, so they are not drift.
$volatileLine = '^\s*"(version|templateHash)":'

function Get-ComparableContent([string]$Path) {
    @((Get-Content $Path) | Where-Object { $_ -notmatch $volatileLine })
}

try {
    New-Item -ItemType Directory -Force -Path (Join-Path $workRoot 'settings') | Out-Null
    Copy-Item -Recurse -Path $infrastructureDir -Destination $workRoot
    Copy-Item -Recurse -Path (Join-Path $deploymentRoot 'settings/templates') -Destination (Join-Path $workRoot 'settings')

    # Same first-run copy Deploy.ps1 does, just into the throwaway tree.
    Initialize-DeploymentSettings -DeploymentRoot $workRoot | Out-Null

    $workInfrastructureDir = Join-Path $workRoot 'infrastructure'

    # Bicep inlines multi-line strings verbatim, line endings included, so a CRLF working copy
    # (core.autocrlf on Windows) would compile to different JSON than the LF sources in git.
    foreach ($bicep in Get-ChildItem -Path $workInfrastructureDir -Filter '*.bicep' -Recurse -File) {
        $text = [IO.File]::ReadAllText($bicep.FullName)
        [IO.File]::WriteAllText($bicep.FullName, $text.Replace("`r`n", "`n"))
    }

    $stale = [System.Collections.Generic.List[string]]::new()
    $compiled = 0

    foreach ($bicep in Get-ChildItem -Path $infrastructureDir -Filter '*.bicep' -Recurse -File) {
        $committedJson = [IO.Path]::ChangeExtension($bicep.FullName, '.json')

        if (-not (Test-Path $committedJson)) {
            continue
        }

        $relative = $bicep.FullName.Substring($infrastructureDir.Length + 1)
        $workBicep = Join-Path $workInfrastructureDir $relative
        $workJson = [IO.Path]::ChangeExtension($workBicep, '.json')
        $displayName = "Deployment/infrastructure/$($relative.Replace('\', '/'))"

        az bicep build --file $workBicep --outfile $workJson --only-show-errors
        if ($LASTEXITCODE -ne 0) { throw "az bicep build failed for $displayName." }

        $compiled++

        $differs = $null -ne (Compare-Object (Get-ComparableContent $committedJson) (Get-ComparableContent $workJson) -SyncWindow 0)

        if ($Check) {
            if ($differs) { $stale.Add([IO.Path]::ChangeExtension($displayName, '.json')) }
        }
        elseif ($differs) {
            # LF, no BOM — the same bytes `az bicep build` produces on Linux, so .gitattributes'
            # eol=lf and this script agree.
            $text = [IO.File]::ReadAllText($workJson).Replace("`r`n", "`n")
            [IO.File]::WriteAllText($committedJson, $text, [Text.UTF8Encoding]::new($false))
            Write-Host "Updated $([IO.Path]::ChangeExtension($displayName, '.json'))" -ForegroundColor Green
        }
    }

    if ($stale.Count -gt 0) {
        Write-Host 'Committed ARM JSON is out of date with its Bicep source:' -ForegroundColor Red
        $stale | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
        Write-Host 'Run .\Deployment\tools\Build-ArmTemplates.ps1 (without -Check) and commit the result.' -ForegroundColor Red
        exit 1
    }

    Write-Host "Compiled $compiled template(s); $(if ($Check) { 'all up to date' } else { 'committed JSON refreshed where it differed' })." -ForegroundColor Green
}
finally {
    Remove-Item -Recurse -Force -Path $workRoot -ErrorAction SilentlyContinue
}
