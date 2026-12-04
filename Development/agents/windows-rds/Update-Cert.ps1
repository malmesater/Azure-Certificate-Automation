#
# Azure Key Vault SSL Certificate - Remote Desktop Services deployment (Connection Broker) Script
# Sets the renewed certificate on every role of a Remote Desktop Services deployment - RD Gateway,
# RD Web Access, RD Publishing and the RD Connection Broker redirector - in one go, the same as
# running Set-RDCertificate once per role against the Connection Broker.
#
# Run it against the machine that is the deployment's Connection Broker. It reads which roles the
# deployment actually has (Get-RDCertificate) and changes only those that do not already use the
# expected certificate, so a deployment without, say, RD Web Access works without any setting.
#
# Unlike agents/windows-rdgateway/Update-Cert.ps1 this script fetches the certificate from Key Vault
# itself, using the machine's own managed identity - exactly like agents/windows-apache2/Reload-Cert.ps1.
# That is forced: Set-RDCertificate has to hand the certificate, private key included, to the other
# role servers, and the Azure Key Vault VM extension imports the key as non-exportable. The bot still
# never transmits certificate bytes and no RBAC beyond the extension's own "Key Vault Secrets User"
# role is involved. The PFX only exists as a temporary file (SYSTEM and Administrators only) for the
# few seconds Set-RDCertificate needs it, protected by a random one-time password, and is then deleted.
#
# Usage: powershell.exe -File Update-Cert.ps1
#
# Requirements:
#   - Run on the RDS deployment's Connection Broker (the RemoteDesktop PowerShell module installed)
#   - System-assigned Managed Identity on the host, with "Key Vault Secrets User" on the bot's vault
#   - The broker's computer account allowed to manage the other role servers (the default for an RDS
#     deployment: its "RDS Management Servers" group is a local administrator on every role server)
#
# Note: Set-RDCertificate restarts the services of the role it changes (for example the gateway
# service), which briefly drops the connections open through them.
#

$ErrorActionPreference = "Stop"

# ============================================================================
# CONFIGURATION - UPDATE THESE VALUES
# ============================================================================

$KeyVaultName       = "KEYVAULT-NAME"        # Key Vault holding the certificate
$CertName           = "CERTIFICATE-NAME"     # Secret name in Key Vault (PFX format)
$ExpectedThumbprint = "EXPECTED-THUMBPRINT"  # SHA1 thumbprint (uppercase hex, no separators) expected in Key Vault

# ============================================================================
# CONSTANTS
# ============================================================================

$ResultLabel        = "rdsdeployment"

$ImdsTokenUri       = "http://169.254.169.254/metadata/identity/oauth2/token"
$ImdsApiVersion     = "2018-02-01"

# Azure Arc-enabled servers don't serve the Azure VM IMDS endpoint. The Hybrid Instance Metadata
# Service (HIMDS) the Connected Machine agent runs listens locally instead, and requires a
# challenge-response handshake - see Get-ArcManagedIdentityToken.
$ArcTokenUri        = "http://localhost:40342/metadata/identity/oauth2/token"
$ArcApiVersion      = "2020-06-01"

$KeyVaultApiVersion = "7.4"
$KeyVaultResource   = "https://vault.azure.net"

$LogDir  = "C:\ProgramData\AutoCert\Logs"
$TempDir = "C:\ProgramData\AutoCert\tmp"
$LogPath = Join-Path $LogDir "update-cert-rds-$(Get-Date -Format 'yyyyMMdd-HHmmss').log"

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

# Structured result line the bot parses (RunCommandResultMapper). "site" carries the service id and
# "bindings" the number of roles in the deployment.
function Emit-Result([string]$Status, [string]$ReasonCode, [int]$Bindings = 0) {
    $resultLine = "##ACR-RESULT## status=$Status thumbprint=$ExpectedThumbprint site=$ResultLabel bindings=$Bindings reason=$ReasonCode"
    Write-Host $resultLine
    Log $resultLine
}

function Fail([string]$Message, [string]$ReasonCode, [int]$Bindings = 0) {
    Log "ERROR: $Message"
    Emit-Result -Status "FAILED" -ReasonCode $ReasonCode -Bindings $Bindings
    exit 1
}

<# .SYNOPSIS True when this machine is Azure Arc-enabled rather than a native Azure VM (see windows-apache2/Reload-Cert.ps1). #>
function Test-IsArcMachine {
    return $null -ne (Get-Service -Name himds -ErrorAction SilentlyContinue)
}

<# .SYNOPSIS Fetches an OAuth2 access token for the host's system-assigned managed identity (native Azure VM). #>
function Get-AzureVmManagedIdentityToken([string]$ResourceUri) {
    $uri = "{0}?api-version={1}&resource={2}" -f $ImdsTokenUri, $ImdsApiVersion, [System.Uri]::EscapeDataString($ResourceUri)
    try {
        return (Invoke-RestMethod -Uri $uri -Method Get -Headers @{ Metadata = "true" } -TimeoutSec 10).access_token
    } catch {
        Fail "Failed to obtain a managed identity token from IMDS: $($_.Exception.Message). Verify the VM has a system-assigned managed identity enabled." "imds-token-failed"
    }
}

<#
.SYNOPSIS
    Fetches an OAuth2 access token from the Arc Hybrid Instance Metadata Service.
.DESCRIPTION
    Arc answers the first request with 401 and a "WWW-Authenticate: Basic realm=<path>" header; the
    caller reads the file at that path and echoes its contents back as the Basic credential. The file
    is readable only by local administrators, so possession proves the caller is privileged here.
    runCommand runs as SYSTEM, which qualifies. The file contents are the credential verbatim.
#>
function Get-ArcManagedIdentityToken([string]$ResourceUri) {
    $endpoint = if ($env:IDENTITY_ENDPOINT) { $env:IDENTITY_ENDPOINT } else { $ArcTokenUri }
    $uri = "{0}?api-version={1}&resource={2}" -f $endpoint, $ArcApiVersion, [System.Uri]::EscapeDataString($ResourceUri)

    $challengeFile = $null
    try {
        Invoke-WebRequest -Uri $uri -Method Get -Headers @{ Metadata = "true" } -UseBasicParsing -TimeoutSec 15 | Out-Null
    } catch {
        $response = $_.Exception.Response
        if ($null -ne $response -and [int]$response.StatusCode -eq 401) {
            $header = $response.Headers["WWW-Authenticate"]
            if ($header -match 'realm=(.+)\s*$') {
                $challengeFile = $Matches[1].Trim().Trim('"')
            }
        } else {
            Fail "Failed to reach the Arc identity endpoint at $endpoint : $($_.Exception.Message). Verify the Connected Machine agent (himds) is running." "arc-imds-unreachable"
        }
    }

    if (-not $challengeFile) {
        Fail "The Arc identity endpoint did not return the expected 401 challenge, so no token could be requested. Verify the Connected Machine agent is healthy (azcmagent show)." "arc-challenge-missing"
    }

    if (-not (Test-Path $challengeFile)) {
        Fail "The Arc identity endpoint referenced challenge file '$challengeFile', which does not exist." "arc-challenge-file-missing"
    }

    try {
        $secret = (Get-Content -Path $challengeFile -Raw).Trim()
    } catch {
        Fail "Could not read the Arc challenge file '$challengeFile': $($_.Exception.Message). It is readable only by local administrators - this script must run elevated." "arc-challenge-unreadable"
    }

    try {
        return (Invoke-RestMethod -Uri $uri -Method Get -Headers @{ Metadata = "true"; Authorization = "Basic $secret" } -TimeoutSec 15).access_token
    } catch {
        Fail "The Arc identity endpoint rejected the challenge response: $($_.Exception.Message)." "arc-token-failed"
    }
}

<# .SYNOPSIS Fetches a managed identity token, whichever kind of machine this is. #>
function Get-ManagedIdentityToken([string]$ResourceUri) {
    $token = if (Test-IsArcMachine) {
        Log "Azure Arc-enabled machine detected - using the Hybrid Instance Metadata Service."
        Get-ArcManagedIdentityToken $ResourceUri
    } else {
        Get-AzureVmManagedIdentityToken $ResourceUri
    }

    if (-not $token) {
        Fail "The identity endpoint returned a response with no access_token field." "imds-token-failed"
    }

    return $token
}

<# .SYNOPSIS Downloads the certificate's PFX bytes from Key Vault. #>
function Get-KeyVaultCertificatePfx([string]$AccessToken) {
    $uri = "https://{0}.vault.azure.net/secrets/{1}?api-version={2}" -f $KeyVaultName, $CertName, $KeyVaultApiVersion
    try {
        $response = Invoke-RestMethod -Uri $uri -Method Get -Headers @{ Authorization = "Bearer $AccessToken" } -TimeoutSec 30
    } catch {
        Fail "Failed to read secret '$CertName' from Key Vault '$KeyVaultName': $($_.Exception.Message). Verify the machine's identity holds 'Key Vault Secrets User' on the vault." "keyvault-fetch-failed"
    }

    if (-not $response.value) {
        Fail "Key Vault returned secret '$CertName' with no value." "keyvault-fetch-failed"
    }

    return [Convert]::FromBase64String($response.value)
}

<# .SYNOPSIS Restricts a path to SYSTEM and the local Administrators group, breaking inheritance. #>
function Set-RestrictiveAcl([string]$Path) {
    $acl = Get-Acl -Path $Path
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($rule in @($acl.Access)) { [void]$acl.RemoveAccessRule($rule) }

    foreach ($identity in @("NT AUTHORITY\SYSTEM", "BUILTIN\Administrators")) {
        $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule(
            $identity, "FullControl", "ContainerInherit,ObjectInherit", "None", "Allow")))
    }

    Set-Acl -Path $Path -AclObject $acl
}

<# .SYNOPSIS A random one-time password for the temporary PFX. #>
function New-OneTimePassword {
    $bytes = New-Object byte[] 24
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    return [Convert]::ToBase64String($bytes)
}

<# .SYNOPSIS The deployment's roles with the certificate each one currently uses. #>
function Get-DeploymentCertificates([string]$ConnectionBroker) {
    return @(Get-RDCertificate -ConnectionBroker $ConnectionBroker -ErrorAction Stop)
}

# ============================================================================
# MAIN
# ============================================================================
# Wrapped in try/catch so ANY unexpected terminating error always results in an explicit, non-zero
# `exit` call - see agents/windows-iis/Bind-Cert.ps1.
$pfxPath = $null

try {
    Log "Starting RDS deployment certificate update for '$CertName' (expecting thumbprint $ExpectedThumbprint)..."

    # Validated by SHAPE (40 hex chars) rather than against the literal placeholder text - see the
    # identical guard in agents/windows-iis/Bind-Cert.ps1 for why.
    if ($ExpectedThumbprint -notmatch '^[A-Fa-f0-9]{40}$') {
        Fail "No valid expected thumbprint was substituted into this script (got '$ExpectedThumbprint') - it must be rendered by the distributor, not run as-is." "thumbprint-not-substituted"
    }

    $ExpectedThumbprint = $ExpectedThumbprint.ToUpper()

    try {
        Import-Module RemoteDesktop -ErrorAction Stop
    } catch {
        Fail "The RemoteDesktop PowerShell module could not be loaded: $($_.Exception.Message). Run this against the RDS deployment's Connection Broker." "rds-module-missing"
    }

    # Set-RDCertificate wants the broker's fully qualified name; this machine is the broker.
    $connectionBroker = [System.Net.Dns]::GetHostEntry([System.Net.Dns]::GetHostName()).HostName
    Log "Connection Broker: $connectionBroker"

    try {
        $current = Get-DeploymentCertificates $connectionBroker
    } catch {
        Fail "Could not read the RDS deployment's certificates from '$connectionBroker': $($_.Exception.Message). This machine must be the Connection Broker of an RDS deployment." "not-a-connection-broker"
    }

    if ($current.Count -eq 0) {
        Fail "The RDS deployment reports no roles with a certificate." "rds-no-roles"
    }

    $pending = @($current | Where-Object { ([string]$_.Thumbprint).ToUpper() -ne $ExpectedThumbprint })

    foreach ($entry in $current) {
        Log ("  {0}: {1}" -f $entry.Role, $(if ($pending -contains $entry) { "needs the new certificate" } else { "already up to date" }))
    }

    if ($pending.Count -eq 0) {
        Log "No new certificate detected - no action needed."
        Emit-Result -Status "SKIPPED" -ReasonCode "no-change-needed" -Bindings $current.Count
        exit 0
    }

    # PowerShell 5.1 still negotiates TLS 1.0 by default on some builds; both IMDS and Key Vault
    # require 1.2.
    [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.SecurityProtocolType]::Tls12

    $token = Get-ManagedIdentityToken $KeyVaultResource
    $pfxBytes = Get-KeyVaultCertificatePfx $token

    $collection = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2Collection
    try {
        # Exportable is what lets the certificate be re-exported below, and is unrelated to the store
        # copy the Key Vault extension maintains - this key never goes near the machine's store.
        $collection.Import($pfxBytes, "", [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]"MachineKeySet,Exportable")
    } catch {
        Fail "Failed to parse the PFX returned by Key Vault: $($_.Exception.Message)" "pfx-parse-failed"
    } finally {
        [array]::Clear($pfxBytes, 0, $pfxBytes.Length)
    }

    $leaf = $collection | Where-Object { $_.HasPrivateKey } | Select-Object -First 1
    if ($null -eq $leaf) {
        Fail "The PFX returned by Key Vault contains no certificate with a private key." "pfx-no-private-key"
    }

    if ($leaf.Thumbprint -ne $ExpectedThumbprint) {
        Fail "Key Vault returned thumbprint $($leaf.Thumbprint) but the bot expected $ExpectedThumbprint. The vault may not have finished publishing the renewed version yet." "thumbprint-mismatch"
    }

    Log "Certificate $($leaf.Thumbprint) retrieved from Key Vault."

    # Set-RDCertificate -ImportPath needs a PFX file and a password, and Key Vault's PFX has none -
    # so re-export it, with a random one-time password, to a file only SYSTEM/Administrators can read.
    $password = New-OneTimePassword
    $securePassword = ConvertTo-SecureString -String $password -AsPlainText -Force

    if (-not (Test-Path $TempDir)) { New-Item -ItemType Directory -Force -Path $TempDir | Out-Null }
    Set-RestrictiveAcl $TempDir

    $pfxPath = Join-Path $TempDir ("rds-{0}.pfx" -f [Guid]::NewGuid().ToString("N"))
    [System.IO.File]::WriteAllBytes($pfxPath, $collection.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $password))

    $failedRoles = @()

    foreach ($entry in $pending) {
        $role = [string]$entry.Role
        Log "Setting the certificate for role $role..."
        try {
            Set-RDCertificate -Role $role -ImportPath $pfxPath -Password $securePassword -ConnectionBroker $connectionBroker -Force -ErrorAction Stop
        } catch {
            Log "Error: Set-RDCertificate failed for role ${role}: $($_.Exception.Message)"
            $failedRoles += $role
        }
    }

    # Ground truth: read the deployment back instead of trusting the cmdlet's silence.
    $after = Get-DeploymentCertificates $connectionBroker
    $stillWrong = @($after | Where-Object { ([string]$_.Thumbprint).ToUpper() -ne $ExpectedThumbprint } | ForEach-Object { [string]$_.Role })

    if ($failedRoles.Count -gt 0 -or $stillWrong.Count -gt 0) {
        $roles = @($failedRoles + $stillWrong | Select-Object -Unique) -join ", "
        Fail "These roles did not end up on certificate ${ExpectedThumbprint}: $roles. See the lines above for the error from Set-RDCertificate." "set-rdcertificate-failed" $after.Count
    }

    Log "Every role of the RDS deployment now uses certificate $ExpectedThumbprint."
    Emit-Result -Status "SUCCEEDED" -ReasonCode "new-cert-installed" -Bindings $after.Count
    exit 0
}
catch {
    $errorMsg = "Unhandled error during RDS deployment certificate update: $($_.Exception.Message). Stack: $($_.ScriptStackTrace)"
    Log "Error: $errorMsg"
    Emit-Result -Status "FAILED" -ReasonCode "unhandled-exception"
    exit 1
}
finally {
    # The temporary PFX must not outlive the run, whichever way it ended.
    if ($pfxPath -and (Test-Path $pfxPath)) {
        Remove-Item -Path $pfxPath -Force -ErrorAction SilentlyContinue
    }
}
