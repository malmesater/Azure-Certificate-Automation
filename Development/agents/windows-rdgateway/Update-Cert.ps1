#
# Azure Key Vault SSL Certificate - Remote Desktop Gateway (RD Gateway) Script
# Points the RD Gateway role at a certificate the Azure Key Vault VM extension already synced into
# the machine's certificate store, and restarts the gateway service so it starts using it.
#
# This script does NOT talk to Key Vault or fetch any certificate itself. The Azure Key Vault VM
# extension (Microsoft.Azure.KeyVault/KeyVaultForWindows) is what keeps Cert:\LocalMachine\My in
# sync with Key Vault - this script only waits for the expected certificate to show up there, then
# selects it as the RD Gateway server certificate (the same setting as RD Gateway Manager >
# Properties > SSL Certificate > "Select an existing certificate").
#
# Usage: powershell.exe -File Update-Cert.ps1
#
# Requirements:
#   - The Azure Key Vault VM extension already installed and observing this certificate (the
#     distributor ensures this before ever running this script)
#   - The Remote Desktop Gateway role service installed (RemoteDesktopServices PowerShell module and
#     the TSGateway service)
#
# Note: the RD Gateway service only reads its certificate at start-up, so a restart is unavoidable.
# Restarting it drops the RD Gateway connections that are open at that moment; clients reconnect.
#

$ErrorActionPreference = "Stop"

# ============================================================================
# CONFIGURATION - UPDATE THESE VALUES
# ============================================================================

$ExpectedThumbprint = "EXPECTED-THUMBPRINT"     # Thumbprint the Key Vault extension is expected to have synced into the local store

# ============================================================================
# CONSTANTS
# ============================================================================

$ServiceName = "TSGateway"
$ThumbprintPath = "RDS:\GatewayServer\SSLCertificate\Thumbprint"
$ResultLabel = "rdgateway"

$LogDir = "C:\ProgramData\AutoCert\Logs"
$LogPath = Join-Path $LogDir "update-cert-rdgateway-$(Get-Date -Format 'yyyyMMdd-HHmmss').log"

# How long to wait for the Key Vault VM extension to sync the certificate into the local store
# before giving up - same budget and reasoning as agents/windows-iis/Bind-Cert.ps1.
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

# Structured result line the bot parses (RunCommandResultMapper). "site" carries the service id.
function Emit-Result([string]$Status, [string]$ReasonCode, [string]$Thumbprint = $ExpectedThumbprint) {
    $resultLine = "##ACR-RESULT## status=$Status thumbprint=$Thumbprint site=$ResultLabel bindings=1 reason=$ReasonCode"
    Write-Host $resultLine
    Log $resultLine
}

function Fail([string]$Message, [string]$ReasonCode) {
    Log "ERROR: $Message"
    Emit-Result -Status "FAILED" -ReasonCode $ReasonCode
    exit 1
}

function Get-CertificateState([string]$Thumbprint) {
    $cert = Get-Item -Path "Cert:\LocalMachine\My\$Thumbprint" -ErrorAction SilentlyContinue
    if ($cert) {
        return @{ Exists = $true; HasPrivateKey = $cert.HasPrivateKey }
    }
    return @{ Exists = $false; HasPrivateKey = $false }
}

function Get-GatewayThumbprint {
    try {
        $value = (Get-Item -Path $ThumbprintPath -ErrorAction Stop).CurrentValue
        if ($null -eq $value) { return "" }
        return ([string]$value).Trim().ToUpper()
    } catch {
        return ""
    }
}

<#
.SYNOPSIS
    Grants the RD Gateway service account read access to the certificate's private key.
.DESCRIPTION
    The Key Vault extension gives only SYSTEM and Administrators access to the private key unless
    its "accounts" setting is used. The RD Gateway service normally runs as NETWORK SERVICE, which
    would then be unable to use the key (the gateway fails to start with its certificate). This
    reads the account the service really runs as and adds a read ACE for exactly that account.
    Best-effort: a failure is logged as a warning, the final service-running check is the verdict.
#>
function Grant-ServiceKeyAccess($Certificate) {
    try {
        $service = Get-CimInstance -ClassName Win32_Service -Filter "Name='$ServiceName'" -ErrorAction Stop
        $startName = [string]$service.StartName

        if ([string]::IsNullOrWhiteSpace($startName) -or $startName -match '^(LocalSystem|NT AUTHORITY\\SYSTEM)$') {
            return
        }

        $sid = switch -Regex ($startName) {
            '^NT AUTHORITY\\NetworkService$' { New-Object System.Security.Principal.SecurityIdentifier "S-1-5-20" }
            '^NT AUTHORITY\\LocalService$'   { New-Object System.Security.Principal.SecurityIdentifier "S-1-5-19" }
            default { (New-Object System.Security.Principal.NTAccount $startName).Translate([System.Security.Principal.SecurityIdentifier]) }
        }

        $key = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($Certificate)
        if ($null -eq $key) { $key = [System.Security.Cryptography.X509Certificates.ECDsaCertificateExtensions]::GetECDsaPrivateKey($Certificate) }
        if ($null -eq $key) {
            Log "Warning: could not open the certificate's private key to grant '$startName' access."
            return
        }

        $uniqueName = $key.Key.UniqueName
        $keyFile = Get-ChildItem -Path "$env:ProgramData\Microsoft\Crypto" -Recurse -Filter $uniqueName -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($null -eq $keyFile) {
            Log "Warning: private key file '$uniqueName' not found on disk, so '$startName' was not granted access."
            return
        }

        $acl = Get-Acl -Path $keyFile.FullName
        $rule = New-Object System.Security.AccessControl.FileSystemAccessRule($sid, "Read", "Allow")
        $acl.AddAccessRule($rule)
        Set-Acl -Path $keyFile.FullName -AclObject $acl
        Log "Granted '$startName' read access to the certificate's private key."
    } catch {
        Log "Warning: could not grant the RD Gateway service account access to the private key: $($_.Exception.Message)"
    }
}

# ============================================================================
# MAIN
# ============================================================================
# Wrapped in try/catch so ANY unexpected terminating error always results in an explicit, non-zero
# `exit` call - see agents/windows-iis/Bind-Cert.ps1.
try {
    Log "Starting RD Gateway certificate update..."

    # Validated by SHAPE (40 hex chars) rather than against the literal placeholder text - see the
    # identical guard in agents/windows-iis/Bind-Cert.ps1 for why.
    if ($ExpectedThumbprint -notmatch '^[A-Fa-f0-9]{40}$') {
        Fail "No valid expected thumbprint was substituted into this script (got '$ExpectedThumbprint') - it must be rendered by the distributor, not run as-is." "thumbprint-not-substituted"
    }

    $ExpectedThumbprint = $ExpectedThumbprint.ToUpper()

    $certState = Get-CertificateState $ExpectedThumbprint
    $waited = 0
    while (-not ($certState.Exists -and $certState.HasPrivateKey) -and $waited -lt $MaxWaitSeconds) {
        Log "Certificate $ExpectedThumbprint not yet present in Cert:\LocalMachine\My - waiting for the Key Vault extension to sync it ($waited/$MaxWaitSeconds sec)..."
        Start-Sleep -Seconds $PollIntervalSeconds
        $waited += $PollIntervalSeconds
        $certState = Get-CertificateState $ExpectedThumbprint
    }

    if (-not ($certState.Exists -and $certState.HasPrivateKey)) {
        Fail "Certificate $ExpectedThumbprint did not appear in the certificate store within $MaxWaitSeconds seconds." "cert-not-synced-timeout"
    }

    Log "Certificate $ExpectedThumbprint found in store after $waited sec."

    try {
        Import-Module RemoteDesktopServices -ErrorAction Stop
    } catch {
        Fail "The RemoteDesktopServices module could not be loaded: $($_.Exception.Message). Install the Remote Desktop Gateway role service on this machine." "rdgateway-not-installed"
    }

    if (-not (Test-Path -Path $ThumbprintPath)) {
        Fail "The RD Gateway SSL certificate setting ($ThumbprintPath) is not available. Install the Remote Desktop Gateway role service on this machine." "rdgateway-not-installed"
    }

    $service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
    if ($null -eq $service) {
        Fail "No Windows service named '$ServiceName' exists. Install the Remote Desktop Gateway role service on this machine." "rdgateway-not-installed"
    }

    # Ground-truth check: is the gateway already using it, and running?
    if ((Get-GatewayThumbprint) -eq $ExpectedThumbprint -and $service.Status -eq 'Running') {
        Log "No new certificate detected - no action needed."
        Emit-Result -Status "SKIPPED" -ReasonCode "no-change-needed"
        exit 0
    }

    $certificate = Get-Item -Path "Cert:\LocalMachine\My\$ExpectedThumbprint"
    Grant-ServiceKeyAccess $certificate

    Log "Selecting certificate $ExpectedThumbprint as the RD Gateway SSL certificate..."
    try {
        Set-Item -Path $ThumbprintPath -Value $ExpectedThumbprint -ErrorAction Stop
    } catch {
        Fail "Failed to set the RD Gateway SSL certificate: $($_.Exception.Message)" "rdgateway-set-failed"
    }

    # The gateway only reads its certificate when the service starts.
    Log "Restarting the $ServiceName service..."
    try {
        Restart-Service -Name $ServiceName -Force -ErrorAction Stop
    } catch {
        Fail "Failed to restart the $ServiceName service: $($_.Exception.Message)" "rdgateway-restart-failed"
    }

    $service = Get-Service -Name $ServiceName
    if ($service.Status -ne 'Running') {
        Fail "The $ServiceName service is not running after the restart. If the service account cannot read the certificate's private key it will not start - check the System event log." "rdgateway-not-running-after-restart"
    }

    $bound = Get-GatewayThumbprint
    if ($bound -ne $ExpectedThumbprint) {
        Fail "RD Gateway reports certificate '$bound' after the update, expected $ExpectedThumbprint." "verification-thumbprint-mismatch"
    }

    Log "RD Gateway is now using certificate $ExpectedThumbprint."
    Emit-Result -Status "SUCCEEDED" -ReasonCode "new-cert-installed"
    exit 0
}
catch {
    $errorMsg = "Unhandled error during RD Gateway certificate update: $($_.Exception.Message). Stack: $($_.ScriptStackTrace)"
    Log "Error: $errorMsg"
    Emit-Result -Status "FAILED" -ReasonCode "unhandled-exception"
    exit 1
}
