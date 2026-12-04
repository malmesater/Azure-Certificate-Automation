#
# Azure Key Vault SSL Certificate - Apache (Windows) Reload Script
# Materializes a renewed certificate as PEM files and restarts Apache.
#
# Unlike agents/windows-iis/Bind-Cert.ps1, this script fetches the certificate from Key Vault
# itself, using the machine's own managed identity. That is not a design preference - it is forced:
# the Azure Key Vault VM extension imports the private key into Cert:\LocalMachine\My as a CNG key
# with CngExportPolicies.None, so it can never be exported back out to the PEM file Apache's
# OpenSSL-based mod_ssl requires. Verified on live Azure VMs; the extension's
# secretsManagementSettings schema exposes no knob to change it.
#
# The trust model is unchanged from the extension path: the bot never transmits certificate bytes,
# the machine authenticates as itself, and no RBAC beyond the "Key Vault Secrets User" role the
# extension already needs is involved.
#
# Usage: powershell.exe -File Reload-Cert.ps1
#
# Requirements:
#   - PowerShell 5.1+ (built-in on Windows Server 2016+)
#   - System-assigned Managed Identity on the host, with "Key Vault Secrets User" on the bot's vault
#   - Apache installed and registered as a Windows service
#

$ErrorActionPreference = "Stop"

# ============================================================================
# CONFIGURATION - UPDATE THESE VALUES
# ============================================================================

$KeyVaultName       = "KEYVAULT-NAME"                # Key Vault holding the certificate
$CertName           = "CERTIFICATE-NAME"             # Secret name in Key Vault (PFX format)
$ExpectedThumbprint = "EXPECTED-THUMBPRINT"          # SHA1 thumbprint (uppercase hex, no separators) expected in Key Vault

# Base64-encoded (SEC-02): these three are free-form operator-supplied text that would otherwise sit
# inside double-quoted PowerShell strings, where a value containing $(...), a backtick or a quote
# would be evaluated rather than treated as data. Same defence RunCommandScripts already applies to
# the IIS bind script's siteName/hostName and to the script body itself.
$ServiceNameBase64  = "APACHE-SERVICE-NAME-BASE64"   # Windows service name Apache runs under
$CertPathBase64     = "APACHE-CERT-PATH-BASE64"      # Destination for the full-chain PEM (SSLCertificateFile)
$KeyPathBase64      = "APACHE-KEY-PATH-BASE64"       # Destination for the private key PEM (SSLCertificateKeyFile)

# ============================================================================
# CONSTANTS
# ============================================================================

$ImdsTokenUri       = "http://169.254.169.254/metadata/identity/oauth2/token"
$ImdsApiVersion     = "2018-02-01"

# Azure Arc-enabled servers don't serve the Azure VM IMDS endpoint. The Hybrid Instance Metadata
# Service (HIMDS) the Connected Machine agent runs listens locally instead, and requires a
# challenge-response handshake — see Get-ArcManagedIdentityToken.
$ArcTokenUri        = "http://localhost:40342/metadata/identity/oauth2/token"
$ArcApiVersion      = "2020-06-01"

$KeyVaultApiVersion = "7.4"
$KeyVaultResource   = "https://vault.azure.net"

$LogDir   = "C:\ProgramData\AutoCert\Logs"
$StateDir = "C:\ProgramData\AutoCert\state"

# ============================================================================
# FUNCTIONS
# ============================================================================

function Log([string]$Message) {
    $entry = "[{0}] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message
    Write-Host $entry
    try {
        if (-not (Test-Path $LogDir)) { New-Item -ItemType Directory -Force -Path $LogDir | Out-Null }
        Add-Content -Path (Join-Path $LogDir "reload-cert-$CertName-apache2.log") -Value $entry -ErrorAction SilentlyContinue
    } catch { }
}

# Structured result line the bot parses (RunCommandResultMapper.ParseStructuredResult). "site" is
# the service id rather than an IIS site here, matching how the Linux reload scripts report.
function Emit-Result([string]$Status, [string]$Reason) {
    Write-Host ("##ACR-RESULT## status={0} thumbprint={1} site=apache2 bindings=1 reason={2}" -f $Status, $ExpectedThumbprint, $Reason)
}

function Error-Exit([string]$Message, [string]$Reason) {
    Log "ERROR: $Message"
    Emit-Result "FAILED" $Reason
    exit 1
}

<#
.SYNOPSIS
    True when this machine is Azure Arc-enabled rather than a native Azure VM.
.DESCRIPTION
    Detected from the Connected Machine agent's own service ("himds") rather than from the
    IDENTITY_ENDPOINT environment variable the agent also sets: a runCommand process inherits the
    environment block as it was when the parent service started, so a machine onboarded to Arc
    after that point can have the service running but not yet the variable. The service is the
    ground truth either way.
#>
function Test-IsArcMachine {
    return $null -ne (Get-Service -Name himds -ErrorAction SilentlyContinue)
}

<#
.SYNOPSIS
    Fetches an OAuth2 access token for the host's system-assigned managed identity (native Azure VM).
#>
function Get-AzureVmManagedIdentityToken([string]$ResourceUri) {
    $uri = "{0}?api-version={1}&resource={2}" -f $ImdsTokenUri, $ImdsApiVersion, [System.Uri]::EscapeDataString($ResourceUri)
    try {
        return (Invoke-RestMethod -Uri $uri -Method Get -Headers @{ Metadata = "true" } -TimeoutSec 10).access_token
    } catch {
        Error-Exit "Failed to obtain a managed identity token from IMDS: $($_.Exception.Message). Verify the VM has a system-assigned managed identity enabled." "imds-token-failed"
    }
}

<#
.SYNOPSIS
    Fetches an OAuth2 access token from the Arc Hybrid Instance Metadata Service.
.DESCRIPTION
    Arc deliberately does not hand out tokens to anything that can reach localhost. The first
    request is answered with 401 and a "WWW-Authenticate: Basic realm=<path>" header; the caller
    must read the file at that path and echo its contents back as the Basic credential. The file is
    readable only by the local Administrators group (and the himds service account), so possession
    of its contents is the proof that the caller is privileged on this machine. runCommand runs as
    SYSTEM, which qualifies.

    The file contents are the credential verbatim - it is NOT base64(user:password), so it must be
    sent as-is rather than re-encoded.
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
            Error-Exit "Failed to reach the Arc identity endpoint at $endpoint : $($_.Exception.Message). Verify the Connected Machine agent (himds) is running." "arc-imds-unreachable"
        }
    }

    if (-not $challengeFile) {
        Error-Exit "The Arc identity endpoint did not return the expected 401 challenge, so no token could be requested. Verify the Connected Machine agent is healthy (azcmagent show)." "arc-challenge-missing"
    }

    if (-not (Test-Path $challengeFile)) {
        Error-Exit "The Arc identity endpoint referenced challenge file '$challengeFile', which does not exist." "arc-challenge-file-missing"
    }

    try {
        $secret = (Get-Content -Path $challengeFile -Raw).Trim()
    } catch {
        Error-Exit "Could not read the Arc challenge file '$challengeFile': $($_.Exception.Message). It is readable only by local administrators - this script must run elevated (runCommand runs as SYSTEM, which qualifies)." "arc-challenge-unreadable"
    }

    try {
        return (Invoke-RestMethod -Uri $uri -Method Get -Headers @{ Metadata = "true"; Authorization = "Basic $secret" } -TimeoutSec 15).access_token
    } catch {
        Error-Exit "The Arc identity endpoint rejected the challenge response: $($_.Exception.Message)." "arc-token-failed"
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
        Error-Exit "The identity endpoint returned a response with no access_token field." "imds-token-failed"
    }

    return $token
}

<# .SYNOPSIS Downloads the certificate's PFX bytes from Key Vault. #>
function Get-KeyVaultCertificatePfx([string]$AccessToken) {
    $uri = "https://{0}.vault.azure.net/secrets/{1}?api-version={2}" -f $KeyVaultName, $CertName, $KeyVaultApiVersion
    try {
        $response = Invoke-RestMethod -Uri $uri -Method Get -Headers @{ Authorization = "Bearer $AccessToken" } -TimeoutSec 30
    } catch {
        Error-Exit "Failed to read secret '$CertName' from Key Vault '$KeyVaultName': $($_.Exception.Message). Verify the machine's identity holds 'Key Vault Secrets User' on the vault." "keyvault-fetch-failed"
    }

    if (-not $response.value) {
        Error-Exit "Key Vault returned secret '$CertName' with no value." "keyvault-fetch-failed"
    }

    return [Convert]::FromBase64String($response.value)
}

# --- Minimal DER writer, enough for a PKCS#1 RSAPrivateKey -------------------
#
# Deliberately hand-rolled rather than shelling out to openssl.exe: Apache's own bin directory
# usually ships one, but "usually" is not a dependency worth taking, and OpenSSL 3.x refuses the
# legacy RC2 encryption some Key Vault PKCS#12 blobs still use without an explicit -legacy flag.
# Doing it in .NET keeps the conversion deterministic and keeps the PFX off disk entirely.

function New-DerLength([int]$Length) {
    if ($Length -lt 0x80) { return ,([byte[]]@($Length)) }

    $raw = [System.BitConverter]::GetBytes($Length)
    [array]::Reverse($raw)
    $start = 0
    while ($start -lt $raw.Length - 1 -and $raw[$start] -eq 0) { $start++ }
    $significant = $raw[$start..($raw.Length - 1)]

    return ,([byte[]](@([byte](0x80 -bor $significant.Length)) + $significant))
}

function New-DerInteger([byte[]]$Value) {
    $start = 0
    while ($start -lt $Value.Length - 1 -and $Value[$start] -eq 0) { $start++ }
    $trimmed = $Value[$start..($Value.Length - 1)]

    # DER integers are signed; a leading byte with the high bit set would read as negative.
    if (($trimmed[0] -band 0x80) -ne 0) { $trimmed = @([byte]0x00) + $trimmed }

    return ,([byte[]](@([byte]0x02) + (New-DerLength $trimmed.Length) + $trimmed))
}

function New-DerSequence([byte[]]$Content) {
    return ,([byte[]](@([byte]0x30) + (New-DerLength $Content.Length) + $Content))
}

function ConvertTo-Pem([byte[]]$Der, [string]$Label) {
    $base64 = [Convert]::ToBase64String($Der)
    $builder = New-Object System.Text.StringBuilder
    [void]$builder.AppendLine("-----BEGIN $Label-----")
    for ($i = 0; $i -lt $base64.Length; $i += 64) {
        [void]$builder.AppendLine($base64.Substring($i, [Math]::Min(64, $base64.Length - $i)))
    }
    [void]$builder.AppendLine("-----END $Label-----")
    return $builder.ToString()
}

<# .SYNOPSIS Encodes an RSA private key as a PKCS#1 "RSA PRIVATE KEY" PEM. #>
function ConvertTo-RsaPrivateKeyPem($Certificate) {
    $rsa = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($Certificate)
    if ($null -eq $rsa) {
        Error-Exit "The certificate has no RSA private key. Elliptic-curve certificates are not supported by this script yet - issue an RSA certificate for Apache targets." "unsupported-key-type"
    }

    try {
        $p = $rsa.ExportParameters($true)
    } catch {
        Error-Exit "Could not export the private key parameters: $($_.Exception.Message)" "key-export-failed"
    }

    $content =
        (New-DerInteger @([byte]0)) +
        (New-DerInteger $p.Modulus) +
        (New-DerInteger $p.Exponent) +
        (New-DerInteger $p.D) +
        (New-DerInteger $p.P) +
        (New-DerInteger $p.Q) +
        (New-DerInteger $p.DP) +
        (New-DerInteger $p.DQ) +
        (New-DerInteger $p.InverseQ)

    return ConvertTo-Pem (New-DerSequence $content) "RSA PRIVATE KEY"
}

<#
.SYNOPSIS
    Restricts a path to SYSTEM and the local Administrators group, breaking inheritance.
.DESCRIPTION
    Apache on Windows runs as LocalSystem by default, so SYSTEM read access is what mod_ssl needs.
    A deployment that runs Apache under a dedicated service account needs that account added here -
    tracked as a follow-up parameter rather than guessed at.
#>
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

<# .SYNOPSIS Resolves httpd.exe from the Apache Windows service's registered image path. #>
function Resolve-HttpdPath([string]$ServiceName) {
    $service = Get-CimInstance -ClassName Win32_Service -Filter "Name='$ServiceName'" -ErrorAction SilentlyContinue
    if ($null -eq $service) {
        Error-Exit "No Windows service named '$ServiceName' exists. Set the target's apache2.serviceName parameter to the name Apache is actually registered under." "apache-service-not-found"
    }

    # PathName is the full command line, e.g. "C:\Apache24\bin\httpd.exe" -k runservice
    if ($service.PathName -match '^\s*"([^"]+)"' -or $service.PathName -match '^\s*(\S+\.exe)') {
        return $Matches[1]
    }

    Error-Exit "Could not determine httpd.exe from service '$ServiceName' image path: $($service.PathName)" "apache-path-unresolved"
}

# ============================================================================
# MAIN
# ============================================================================

# Validated by SHAPE (40 hex chars) rather than against the literal placeholder text: the
# distributor's substitution is a global find/replace, so comparing against the same placeholder
# string sitting here in this file would itself be rewritten by the substitution it is trying to
# detect the absence of. Same guard, and same reasoning, as the Linux reload scripts.
if ($ExpectedThumbprint -notmatch '^[A-Fa-f0-9]{40}$') {
    Log "ERROR: no valid expected thumbprint was substituted into this script (got '$ExpectedThumbprint') - it must be rendered by the distributor, not run as-is."
    exit 1
}

$ServiceName = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($ServiceNameBase64))
$CertPath    = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($CertPathBase64))
$KeyPath     = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($KeyPathBase64))

Log "Starting Apache certificate reload for '$CertName' (expecting thumbprint $ExpectedThumbprint)..."

$statePath = Join-Path $StateDir "$CertName-apache2.last-thumbprint"
$lastWritten = if (Test-Path $statePath) { (Get-Content -Path $statePath -Raw).Trim() } else { "" }

if ($lastWritten -eq $ExpectedThumbprint -and (Test-Path $CertPath) -and (Test-Path $KeyPath)) {
    Log "No new certificate detected - no action needed."
    Emit-Result "SKIPPED" "no-change-needed"
    exit 0
}

# PowerShell 5.1 still negotiates TLS 1.0 by default on some builds; both IMDS and Key Vault
# require 1.2, and the failure without this is an opaque "underlying connection was closed".
[System.Net.ServicePointManager]::SecurityProtocol = [System.Net.SecurityProtocolType]::Tls12

$token = Get-ManagedIdentityToken $KeyVaultResource
$pfxBytes = Get-KeyVaultCertificatePfx $token

$collection = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2Collection
try {
    # Exportable is what makes the PEM conversion below possible at all, and is unrelated to the
    # store copy the Key Vault extension maintains - this key never goes near the machine's store.
    # No PersistKeySet: the key container is transient and cleaned up when this process exits.
    $collection.Import($pfxBytes, "", [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]"MachineKeySet,Exportable")
} catch {
    Error-Exit "Failed to parse the PFX returned by Key Vault: $($_.Exception.Message)" "pfx-parse-failed"
} finally {
    [array]::Clear($pfxBytes, 0, $pfxBytes.Length)
}

$leaf = $collection | Where-Object { $_.HasPrivateKey } | Select-Object -First 1
if ($null -eq $leaf) {
    Error-Exit "The PFX returned by Key Vault contains no certificate with a private key." "pfx-no-private-key"
}

if ($leaf.Thumbprint -ne $ExpectedThumbprint) {
    Error-Exit "Key Vault returned thumbprint $($leaf.Thumbprint) but the bot expected $ExpectedThumbprint. The vault may not have finished publishing the renewed version yet." "thumbprint-mismatch"
}

Log "Certificate $($leaf.Thumbprint) retrieved from Key Vault."

# Leaf first, then any intermediates the PFX carried. Apache 2.4.8+ reads the whole chain from
# SSLCertificateFile, so a separate SSLCertificateChainFile is neither needed nor written.
$chainPem = ConvertTo-Pem $leaf.RawData "CERTIFICATE"
foreach ($cert in $collection) {
    if ($cert.Thumbprint -ne $leaf.Thumbprint) {
        $chainPem += ConvertTo-Pem $cert.RawData "CERTIFICATE"
    }
}

$keyPem = ConvertTo-RsaPrivateKeyPem $leaf

foreach ($directory in @([System.IO.Path]::GetDirectoryName($CertPath), [System.IO.Path]::GetDirectoryName($KeyPath), $StateDir)) {
    if (-not (Test-Path $directory)) { New-Item -ItemType Directory -Force -Path $directory | Out-Null }
}

# ACL the key's directory BEFORE the key is written into it, so the private key is never briefly
# readable by Users - the ordering SEC-06 flagged the Linux agents for getting backwards.
Set-RestrictiveAcl ([System.IO.Path]::GetDirectoryName($KeyPath))

# UTF8 without BOM: OpenSSL's PEM reader rejects a BOM before the BEGIN line.
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($CertPath, $chainPem, $utf8NoBom)
[System.IO.File]::WriteAllText($KeyPath, $keyPem, $utf8NoBom)
Set-RestrictiveAcl $KeyPath

Log "Wrote $CertPath and $KeyPath."

$httpd = Resolve-HttpdPath $ServiceName

Log "Testing Apache configuration..."
$configTest = & $httpd -t 2>&1
if ($LASTEXITCODE -ne 0) {
    Error-Exit "Apache configuration is invalid, so it was NOT restarted. The certificate files on disk are updated. httpd -t said: $configTest" "apache-config-invalid"
}

# -k restart is Apache's own graceful restart. On Windows it recycles the single child process, so
# in-flight connections can be dropped - briefer than a stop/start, but not zero-impact.
Log "Restarting Apache service '$ServiceName'..."
$restart = & $httpd -k restart -n $ServiceName 2>&1
if ($LASTEXITCODE -ne 0) {
    Error-Exit "Apache restart failed: $restart" "apache-restart-failed"
}

$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($null -eq $service -or $service.Status -ne 'Running') {
    Error-Exit "Apache service '$ServiceName' is not running after the restart." "apache-not-running-after-restart"
}

Set-Content -Path $statePath -Value $ExpectedThumbprint -NoNewline

Log "Certificate updated and Apache restarted."
Emit-Result "SUCCEEDED" "new-cert-installed"
exit 0
