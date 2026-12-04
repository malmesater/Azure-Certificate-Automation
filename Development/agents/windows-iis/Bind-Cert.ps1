#
# Azure Key Vault SSL Certificate - IIS Binding Script
# Binds a certificate the Azure Key Vault VM extension already synced into the machine's
# certificate store to the chosen IIS site's HTTPS binding(s).
#
# This script does NOT talk to Key Vault or fetch any certificate itself. The Azure Key Vault VM
# extension (Microsoft.Azure.KeyVault/KeyVaultForWindows) is what keeps Cert:\LocalMachine\My in
# sync with Key Vault - this script only waits for the expected certificate to show up there, then
# rebinds IIS to it. The bot only runs this script when a target has an IIS site configured; a
# Windows VM/Arc target with no site configured never runs this at all (nothing left to do once the
# extension has delivered the certificate).
#
# Usage: powershell.exe -File Bind-Cert.ps1
#
# Requirements:
#   - The Azure Key Vault VM extension already installed and observing this certificate (the
#     distributor ensures this before ever running this script)
#   - IIS installed on the target site (an HTTPS binding is created automatically below if one
#     doesn't already exist)
#

$ErrorActionPreference = "Stop"

# ============================================================================
# CONFIGURATION - UPDATE THESE VALUES
# ============================================================================

# SEC-02: siteName/hostName arrive base64-encoded rather than as plain substituted text. Both
# placeholders sit inside double-quoted strings below, so a value containing $(...), a backtick, or
# a quote would otherwise be evaluated by PowerShell instead of treated as data — base64 removes
# that hazard regardless of content. Decode-Placeholder also falls back to "" whenever this file is
# copied/run manually without the placeholder replaced (not valid base64) or the distributor left a
# value blank (base64 of an empty string decodes to "" anyway).
function Decode-Placeholder([string]$EncodedValue) {
    if ([string]::IsNullOrEmpty($EncodedValue)) {
        return ""
    }
    try {
        return [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($EncodedValue))
    } catch {
        return ""
    }
}

$SiteName = Decode-Placeholder "IIS-SITE-NAME-BASE64"           # IIS site whose HTTPS binding(s) get rebound
$ExpectedThumbprint = "EXPECTED-THUMBPRINT"                     # Thumbprint the Key Vault extension is expected to have synced into the local store
$HostName = Decode-Placeholder "IIS-HOST-NAME-BASE64"           # Host header to scope the rebind to; blank/unsubstituted = every HTTPS binding on the site (default)

# ============================================================================
# CONSTANTS
# ============================================================================

$LogDir = "C:\ProgramData\AutoCert\Logs"
$LogPath = Join-Path $LogDir "bind-cert-$SiteName-$(Get-Date -Format 'yyyyMMdd-HHmmss').log"

# How long to wait for the Key Vault VM extension to sync the certificate into the local store
# before giving up. The extension's own sync isn't instant even when force-triggered by the
# distributor updating its ARM resource - this budget leaves headroom inside the run command's own
# overall timeout.
$MaxWaitSeconds = 300
$PollIntervalSeconds = 10

# ============================================================================
# FUNCTIONS
# ============================================================================

function Log([string]$Message) {
    $timestamp = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    $logEntry = "[$timestamp] $Message"
    Write-Host $logEntry

    try {
        $null = New-Item -ItemType Directory -Force -Path $LogDir -ErrorAction SilentlyContinue
        Add-Content -Path $LogPath -Value $logEntry -ErrorAction SilentlyContinue
    } catch {
        # Best-effort logging - don't fail the script if log file write fails
    }
}

function Error-Exit([string]$Message) {
    $timestamp = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    $errorEntry = "[$timestamp] ERROR: $Message"
    Write-Host $errorEntry

    try {
        $null = New-Item -ItemType Directory -Force -Path $LogDir -ErrorAction SilentlyContinue
        Add-Content -Path $LogPath -Value $errorEntry -ErrorAction SilentlyContinue
    } catch {
        # Best-effort logging - don't fail the exit
    }

    exit 1
}

function Get-CertificateState {
    <#
    .SYNOPSIS
    Checks if a certificate with the given thumbprint exists in the machine's personal certificate store and has a usable private key.

    .OUTPUTS
    @{ Exists = $true|$false; HasPrivateKey = $true|$false }
    #>
    param(
        [Parameter(Mandatory = $true)]
        [string]$Thumbprint
    )

    try {
        $cert = Get-Item -Path "Cert:\LocalMachine\My\$Thumbprint" -ErrorAction SilentlyContinue
        if ($cert) {
            return @{ Exists = $true; HasPrivateKey = $cert.HasPrivateKey }
        }
        return @{ Exists = $false; HasPrivateKey = $false }
    }
    catch {
        return @{ Exists = $false; HasPrivateKey = $false }
    }
}

function Get-BindingEndpoint {
    <#
    .SYNOPSIS
    Parses the IP/port a WebBinding actually listens on from its authoritative `bindingInformation`
    string (e.g. "*:443:", "[::]:443:", "10.0.0.5:443:contoso.com"), and normalizes the result to
    what `netsh http show sslcert` expects. See agents/windows-iis/Renew-Cert.ps1's identical
    function for the full rationale (kept in sync with that copy).

    .OUTPUTS
    @{ IpAddress = <string>; Port = <string> }
    #>
    param(
        [Parameter(Mandatory = $true)]
        [string]$BindingInformation
    )

    $lastColon = $BindingInformation.LastIndexOf(':')
    $ipAndPort = $BindingInformation.Substring(0, $lastColon)
    $secondLastColon = $ipAndPort.LastIndexOf(':')
    $port = $ipAndPort.Substring($secondLastColon + 1)
    $ip = $ipAndPort.Substring(0, $secondLastColon)

    if ([string]::IsNullOrEmpty($ip) -or $ip -eq "*") {
        $ip = "0.0.0.0"
    } elseif ($ip -eq "::") {
        $ip = "[::]"
    }

    return @{ IpAddress = $ip; Port = $port }
}

function Get-BindingHostHeader {
    <#
    .SYNOPSIS
    Extracts the host header segment from a WebBinding's `bindingInformation` string
    (e.g. "*:443:" -> "", "10.0.0.5:443:api.contoso.com" -> "api.contoso.com"). Host headers never
    contain a colon, so the substring after the last colon is always the whole (possibly empty)
    host header, regardless of the IPv4/IPv6/wildcard shape of the address portion before it.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [string]$BindingInformation
    )

    $lastColon = $BindingInformation.LastIndexOf(':')
    return $BindingInformation.Substring($lastColon + 1)
}

function Get-BindingState {
    <#
    .SYNOPSIS
    Reads back the actual SSL certificate thumbprints currently bound to HTTPS bindings on a given
    IIS site by querying the Windows HTTP API (netsh http show sslcert), independent of in-memory
    binding objects.

    .OUTPUTS
    @{ BindingCount = <int>; BoundThumbprints = @(<thumbprints>); AllMatch = $true|$false; ExpectedThumbprint = <thumbprint> }
    #>
    param(
        [Parameter(Mandatory = $true)]
        [string]$SiteName,

        [Parameter(Mandatory = $true)]
        [string]$ExpectedThumbprint,

        # Scopes the check to bindings whose host header matches. Blank (default) checks every
        # HTTPS binding on the site regardless of host header.
        [Parameter(Mandatory = $false)]
        [string]$HostName = ""
    )

    try {
        $bindings = Get-WebBinding -Name $SiteName -Protocol "https" -ErrorAction SilentlyContinue

        if ($bindings -and -not [string]::IsNullOrEmpty($HostName)) {
            $bindings = $bindings | Where-Object { (Get-BindingHostHeader -BindingInformation $_.bindingInformation) -eq $HostName }
        }

        if (-not $bindings) {
            return @{ BindingCount = 0; BoundThumbprints = @(); AllMatch = $false; ExpectedThumbprint = $ExpectedThumbprint }
        }

        if ($bindings -isnot [System.Array]) {
            $bindings = @($bindings)
        }

        $boundThumbprints = @()
        $allMatch = $true

        foreach ($binding in $bindings) {
            $endpoint = Get-BindingEndpoint -BindingInformation $binding.bindingInformation
            $port = $endpoint.Port
            $ipAddress = $endpoint.IpAddress

            $netshOutput = netsh http show sslcert "ipport=$ipAddress`:$port" 2>$null
            $thumbprintMatch = $netshOutput | Select-String -Pattern "Certificate Hash\s*:\s*([a-f0-9]{40})" -AllMatches

            if ($thumbprintMatch) {
                $thumb = $thumbprintMatch.Matches[0].Groups[1].Value.ToUpper()
                $boundThumbprints += $thumb

                if ($thumb -ne $ExpectedThumbprint.ToUpper()) {
                    $allMatch = $false
                }
            } else {
                $allMatch = $false
            }
        }

        return @{
            BindingCount = $bindings.Count
            BoundThumbprints = $boundThumbprints
            AllMatch = $allMatch
            ExpectedThumbprint = $ExpectedThumbprint
        }
    }
    catch {
        Log "Warning: Could not read binding state via netsh: $($_.Exception.Message)"
        return @{ BindingCount = 0; BoundThumbprints = @(); AllMatch = $false; ExpectedThumbprint = $ExpectedThumbprint }
    }
}

function Emit-Result {
    <#
    .SYNOPSIS
    Emits a structured result line (##ACR-RESULT##) for the distributor to parse, alongside human-readable log lines.
    #>
    param(
        [Parameter(Mandatory = $true)]
        [ValidateSet("SUCCEEDED", "SKIPPED", "FAILED")]
        [string]$Status,

        [Parameter(Mandatory = $false)]
        [string]$Thumbprint = "",

        [Parameter(Mandatory = $true)]
        [string]$SiteName,

        [Parameter(Mandatory = $true)]
        [int]$BindingCount,

        [Parameter(Mandatory = $true)]
        [string]$ReasonCode,

        [Parameter(Mandatory = $false)]
        [string]$HostName = ""
    )

    $hostLabel = if ([string]::IsNullOrEmpty($HostName)) { "(all)" } else { $HostName }
    $resultLine = "##ACR-RESULT## status=$Status thumbprint=$Thumbprint site=$SiteName host=$hostLabel bindings=$BindingCount reason=$ReasonCode"
    Write-Host $resultLine
    Log $resultLine
}

# ============================================================================
# MAIN
# ============================================================================
# Wrapped in try/catch so ANY unexpected terminating error always results in an explicit, non-zero
# `exit` call - see agents/windows-iis/Renew-Cert.ps1 for why this matters to some Run Command hosts.
try {
    $hostLabel = if ([string]::IsNullOrEmpty($HostName)) { "all HTTPS bindings" } else { "the '$HostName' HTTPS binding" }
    Log "Starting IIS certificate binding for site '$SiteName' ($hostLabel)..."
    New-Item -ItemType Directory -Force -Path $LogDir | Out-Null

    # Deliberately validated by SHAPE (40 hex chars) rather than by comparing against the literal
    # "EXPECTED-THUMBPRINT" placeholder text. RenderWindowsBindScript's substitution is a global
    # find/replace, so a literal-text comparison against that same placeholder string, sitting right
    # here in this file, would ALSO get rewritten by the very substitution it's trying to detect the
    # absence of - once rendered with a real thumbprint, this line would read
    # "$ExpectedThumbprint -eq '<the real thumbprint>'", which is always true, so a correctly
    # rendered script would always fail this guard (found live). A shape check has no such
    # self-reference problem.
    if ($ExpectedThumbprint -notmatch '^[A-Fa-f0-9]{40}$') {
        Error-Exit "No valid expected thumbprint was substituted into this script (got '$ExpectedThumbprint') - it must be rendered by the distributor, not run as-is."
    }

    # Wait for the Key Vault VM extension to have synced the certificate into the local store. This
    # is the ground-truth check that absorbs the extension's real sync latency instead of trusting
    # the ARM provisioning state the distributor already observed before triggering this script.
    $certState = Get-CertificateState -Thumbprint $ExpectedThumbprint
    $waited = 0
    while (-not ($certState.Exists -and $certState.HasPrivateKey) -and $waited -lt $MaxWaitSeconds) {
        Log "Certificate $ExpectedThumbprint not yet present in Cert:\LocalMachine\My - waiting for the Key Vault extension to sync it ($waited/$MaxWaitSeconds sec)..."
        Start-Sleep -Seconds $PollIntervalSeconds
        $waited += $PollIntervalSeconds
        $certState = Get-CertificateState -Thumbprint $ExpectedThumbprint
    }

    if (-not ($certState.Exists -and $certState.HasPrivateKey)) {
        Log "Error: Certificate $ExpectedThumbprint did not appear in the certificate store within $MaxWaitSeconds seconds."
        Emit-Result -Status "FAILED" -Thumbprint $ExpectedThumbprint -SiteName $SiteName -HostName $HostName `
            -BindingCount 0 -ReasonCode "cert-not-synced-timeout"
        exit 1
    }

    Log "Certificate $ExpectedThumbprint found in store after $waited sec."

    # Ground-truth check: is it already bound everywhere it needs to be?
    $bindingState = Get-BindingState -SiteName $SiteName -ExpectedThumbprint $ExpectedThumbprint -HostName $HostName
    if ($bindingState.BindingCount -gt 0 -and $bindingState.AllMatch) {
        Log "No new certificate detected - no action needed."
        Emit-Result -Status "SKIPPED" -Thumbprint $ExpectedThumbprint -SiteName $SiteName -HostName $HostName `
            -BindingCount $bindingState.BindingCount -ReasonCode "no-change-needed"
        exit 0
    }

    Log "Importing WebAdministration module..."
    try {
        Import-Module WebAdministration -ErrorAction Stop
    } catch {
        Log "Error: Failed to import WebAdministration module: $($_.Exception.Message)"
        Emit-Result -Status "FAILED" -Thumbprint $ExpectedThumbprint -SiteName $SiteName -HostName $HostName `
            -BindingCount 0 -ReasonCode "webadmin-import-failed"
        exit 1
    }

    $allBindings = Get-WebBinding -Name $SiteName -Protocol "https" -ErrorAction SilentlyContinue
    $bindings = if ($allBindings -and -not [string]::IsNullOrEmpty($HostName)) {
        $allBindings | Where-Object { (Get-BindingHostHeader -BindingInformation $_.bindingInformation) -eq $HostName }
    } else {
        $allBindings
    }

    if (-not $bindings) {
        $newBindingLabel = if ([string]::IsNullOrEmpty($HostName)) { "*:443" } else { "*:443:$HostName" }
        Log "No existing HTTPS binding found on site '$SiteName' for $newBindingLabel - creating one..."
        try {
            if ([string]::IsNullOrEmpty($HostName)) {
                New-WebBinding -Name $SiteName -Protocol "https" -Port 443 -IPAddress "*" -ErrorAction Stop
            } else {
                New-WebBinding -Name $SiteName -Protocol "https" -Port 443 -IPAddress "*" -HostHeader $HostName -ErrorAction Stop
            }
        } catch {
            Log "Error: Failed to create HTTPS binding: $($_.Exception.Message)"
            Emit-Result -Status "FAILED" -Thumbprint $ExpectedThumbprint -SiteName $SiteName -HostName $HostName `
                -BindingCount 0 -ReasonCode "binding-creation-failed"
            exit 1
        }
        $allBindings = Get-WebBinding -Name $SiteName -Protocol "https"
        $bindings = if ([string]::IsNullOrEmpty($HostName)) { $allBindings } else { $allBindings | Where-Object { (Get-BindingHostHeader -BindingInformation $_.bindingInformation) -eq $HostName } }
    }

    if (-not $bindings) {
        Log "Error: No HTTPS binding found and automatic creation failed."
        Emit-Result -Status "FAILED" -Thumbprint $ExpectedThumbprint -SiteName $SiteName -HostName $HostName `
            -BindingCount 0 -ReasonCode "binding-creation-failed"
        exit 1
    }

    if ($bindings -isnot [System.Array]) {
        $bindings = @($bindings)
    }

    $bindingCount = $bindings.Count
    Log "Binding $bindingCount HTTPS binding(s) to certificate $ExpectedThumbprint..."

    foreach ($binding in $bindings) {
        $endpoint = Get-BindingEndpoint -BindingInformation $binding.bindingInformation
        try {
            $binding.AddSslCertificate($ExpectedThumbprint, "my")
            Log "Bound binding ($($endpoint.IpAddress):$($endpoint.Port)) to certificate."
        } catch {
            Log "Warning: Failed to bind certificate to binding ($($endpoint.IpAddress):$($endpoint.Port)): $($_.Exception.Message)"
        }
    }

    # ========================================================================
    # POST-BIND VERIFICATION: Re-read actual machine state
    # ========================================================================

    Log "Performing post-bind verification..."

    # Extended delay to allow IIS AppCmd and HTTP Service config store to sync the new certificate binding.
    Start-Sleep -Milliseconds 1500

    try {
        $flushOutput = netsh http flush configgroup 2>&1
        Log "HTTP Service cache flushed."
    } catch {
        Log "Warning: Could not flush HTTP Service cache, but continuing: $($_.Exception.Message)"
    }

    $postBindState = Get-BindingState -SiteName $SiteName -ExpectedThumbprint $ExpectedThumbprint -HostName $HostName
    Log "Post-bind binding state: BindingCount=$($postBindState.BindingCount) AllMatch=$($postBindState.AllMatch)"

    if (-not $postBindState.AllMatch) {
        Log "Error: Not all HTTPS bindings are correctly bound to the expected certificate."
        Log "Bound thumbprints: $($postBindState.BoundThumbprints -join ', ')"
        Log "Expected thumbprint: $ExpectedThumbprint"
        Emit-Result -Status "FAILED" -Thumbprint $ExpectedThumbprint -SiteName $SiteName -HostName $HostName `
            -BindingCount $postBindState.BindingCount -ReasonCode "verification-binding-mismatch"
        exit 1
    }

    Log "Post-bind verification successful."
    Log "IIS binding(s) refreshed."
    Emit-Result -Status "SUCCEEDED" -Thumbprint $ExpectedThumbprint -SiteName $SiteName -HostName $HostName `
        -BindingCount $postBindState.BindingCount -ReasonCode "new-cert-bound"
    Log "Certificate binding completed."
    exit 0
}
catch {
    $errorMsg = "Unhandled error during certificate binding: $($_.Exception.Message). Stack: $($_.ScriptStackTrace)"
    Log "Error: $errorMsg"
    Emit-Result -Status "FAILED" -Thumbprint "" -SiteName $SiteName -HostName $HostName `
        -BindingCount 0 -ReasonCode "unhandled-exception"
    Error-Exit $errorMsg
}
finally {
    if ($? -eq $false) {
        exit 1
    }
}

exit 0
