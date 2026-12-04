#
# Azure Key Vault SSL Certificate Renewal Script (IIS)
# Automatic retrieval and installation of SSL certificates from Azure Key Vault.
#
# Usage: powershell.exe -File renew-cert.ps1
# Logging: register as a Scheduled Task for automatic execution.
#
# Requirements:
#   - PowerShell 5.1+ (built-in on Windows Server 2016+)
#   - System-assigned Managed Identity configured on the host (Azure Arc or Azure VM)
#   - The Managed Identity must have access to the Key Vault
#     (role: "Key Vault Secrets User")
#   - IIS installed on the target site (an HTTPS binding is created
#     automatically below if one doesn't already exist)
#

$ErrorActionPreference = "Stop"

# ============================================================================
# CONFIGURATION - UPDATE THESE VALUES
# ============================================================================

$KeyVault = "KEYVAULT-NAME"                # Your Azure Key Vault name (NOT the resource ID)
$CertName = "CERTIFICATE-NAME"             # Secret name in Key Vault (PFX format)
$SiteName = "IIS-SITE-NAME"                # IIS site whose HTTPS binding(s) get rebound to the renewed certificate

# Falls back to "Default Web Site" whenever the site name wasn't substituted by the distributor
# (e.g. this file is copied/run manually without the placeholder replaced) or was left blank.
if ([string]::IsNullOrWhiteSpace($SiteName) -or $SiteName -eq "IIS-SITE-NAME") {
    $SiteName = "Default Web Site"
}

$HostName = ""                             # Optional: host header to scope the rebind to. Leave blank to rebind every HTTPS binding on the site (default).

# ============================================================================
# CONSTANTS
# ============================================================================

$MarkerDir = "C:\ProgramData\AutoCert"
$ThumbprintMarkerPath = Join-Path $MarkerDir "$CertName.thumbprint"
$LogDir = "C:\ProgramData\AutoCert\Logs"
$LogPath = Join-Path $LogDir "renew-cert-$CertName-$(Get-Date -Format 'yyyyMMdd-HHmmss').log"

# IMDS (Instance Metadata Service) endpoint for fetching managed identity tokens
# Works reliably on both Azure VMs and Azure Arc machines in SYSTEM context
$ImdsTokenUri = "http://169.254.169.254/metadata/identity/oauth2/token"
$ImdsApiVersion = "2018-02-01"

# Key Vault REST API endpoint and version
$KeyVaultApiVersion = "7.4"

# ============================================================================
# FUNCTIONS
# ============================================================================

function Log([string]$Message) {
    $timestamp = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    $logEntry = "[$timestamp] $Message"
    Write-Host $logEntry
    
    # Always write to log file for diagnostics when run via Azure Run Command
    try {
        $null = New-Item -ItemType Directory -Force -Path $LogDir -ErrorAction SilentlyContinue
        Add-Content -Path $LogPath -Value $logEntry -ErrorAction SilentlyContinue
    } catch {
        # Best-effort logging — don't fail the script if log file write fails
    }
}

function Error-Exit([string]$Message) {
    $timestamp = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    $errorEntry = "[$timestamp] ERROR: $Message"
    Write-Host $errorEntry
    
    # Ensure error is logged even if output capture fails
    try {
        $null = New-Item -ItemType Directory -Force -Path $LogDir -ErrorAction SilentlyContinue
        Add-Content -Path $LogPath -Value $errorEntry -ErrorAction SilentlyContinue
    } catch {
        # Best-effort logging — don't fail the exit
    }
    
    exit 1
}

function Get-CertificateState {
    <#
    .SYNOPSIS
    Checks if a certificate with the given thumbprint exists in the machine's personal certificate store and has a usable private key.
    
    .PARAMETER Thumbprint
    The thumbprint (SHA-1 hash, 40 hex chars) to look for.
    
    .OUTPUTS
    @{
        Exists = $true|$false
        HasPrivateKey = $true|$false
    }
    #>
    param(
        [Parameter(Mandatory = $true)]
        [string]$Thumbprint
    )
    
    try {
        $cert = Get-Item -Path "Cert:\LocalMachine\My\$Thumbprint" -ErrorAction SilentlyContinue
        if ($cert) {
            return @{
                Exists = $true
                HasPrivateKey = $cert.HasPrivateKey
            }
        }
        return @{
            Exists = $false
            HasPrivateKey = $false
        }
    }
    catch {
        return @{
            Exists = $false
            HasPrivateKey = $false
        }
    }
}

function Get-BindingEndpoint {
    <#
    .SYNOPSIS
    Parses the IP/port a WebBinding actually listens on from its authoritative `bindingInformation`
    string (e.g. "*:443:", "[::]:443:", "10.0.0.5:443:contoso.com"), and normalizes the result to
    what `netsh http show sslcert` expects.

    .DESCRIPTION
    Deliberately does NOT read the binding object's `.Port`/`.IpAddress` properties — on some IIS/
    PowerShell combinations those ETS-calculated properties come back blank even though the binding
    itself is fully configured (observed in production: bindings with a real "*:443:" bindingInformation
    but an empty `.Port`), silently breaking downstream verification. `bindingInformation` is the raw
    IIS config attribute and is always populated.

    Splits from the right rather than the left so a bracketed IPv6 literal's own colons (e.g. "[::]")
    don't get misinterpreted as field separators — the host header (last segment) never contains a
    colon, and neither does the port (second-to-last segment).

    Also maps IIS's "*"/empty "all unassigned" IP shorthand to "0.0.0.0" — `netsh http show sslcert`
    lists wildcard IPv4 bindings under "0.0.0.0:<port>", never the literal "*", so querying with "*"
    verbatim never matches and looks exactly like a missing binding.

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
    Reads back the actual SSL certificate thumbprints currently bound to HTTPS bindings on a given IIS site
    by querying the Windows HTTP API (netsh http show sslcert), independent of in-memory binding objects.
    
    .PARAMETER SiteName
    The IIS site name.
    
    .PARAMETER ExpectedThumbprint
    The thumbprint we expect to find bound.
    
    .OUTPUTS
    @{
        BindingCount = <int>
        BoundThumbprints = @(<thumbprints>)
        AllMatch = $true|$false  # true if all bound certs match the expectedThumbprint
        ExpectedThumbprint = <thumbprint>
    }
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
        # Get HTTPS bindings for the site
        $bindings = Get-WebBinding -Name $SiteName -Protocol "https" -ErrorAction SilentlyContinue

        if ($bindings -and -not [string]::IsNullOrEmpty($HostName)) {
            $bindings = $bindings | Where-Object { (Get-BindingHostHeader -BindingInformation $_.bindingInformation) -eq $HostName }
        }

        if (-not $bindings) {
            return @{
                BindingCount = 0
                BoundThumbprints = @()
                AllMatch = $false
                ExpectedThumbprint = $ExpectedThumbprint
            }
        }
        
        # Ensure $bindings is always iterable (even if only one binding)
        if ($bindings -isnot [System.Array]) {
            $bindings = @($bindings)
        }
        
        $boundThumbprints = @()
        $allMatch = $true
        
        foreach ($binding in $bindings) {
            $endpoint = Get-BindingEndpoint -BindingInformation $binding.bindingInformation
            $port = $endpoint.Port
            $ipAddress = $endpoint.IpAddress
            
            # Query Windows HTTP API for the SSL certificate hash bound to this IP:port
            # netsh http show sslcert ipport=<ip>:<port> returns the thumbprint in uppercase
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
        return @{
            BindingCount = 0
            BoundThumbprints = @()
            AllMatch = $false
            ExpectedThumbprint = $ExpectedThumbprint
        }
    }
}

function Emit-Result {
    <#
    .SYNOPSIS
    Emits a structured result line (##ACR-RESULT##) for the distributor to parse, alongside human-readable log lines.
    
    .PARAMETER Status
    'SUCCEEDED', 'SKIPPED', or 'FAILED'
    
    .PARAMETER Thumbprint
    The certificate thumbprint (40-hex), or empty if N/A.
    
    .PARAMETER SiteName
    The IIS site name.
    
    .PARAMETER BindingCount
    Number of HTTPS bindings updated/verified.
    
    .PARAMETER ReasonCode
    Short reason: 'new-cert-installed', 'no-change-needed', 'install-failed', 'verification-failed', 'binding-failed', etc.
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

    # Emit structured result line for distributor parser
    $hostLabel = if ([string]::IsNullOrEmpty($HostName)) { "(all)" } else { $HostName }
    $resultLine = "##ACR-RESULT## status=$Status thumbprint=$Thumbprint site=$SiteName host=$hostLabel bindings=$BindingCount reason=$ReasonCode"
    Write-Host $resultLine
    Log $resultLine
}

function Get-ManagedIdentityToken {
     <#
     .SYNOPSIS
     Fetches an OAuth2 access token from Azure IMDS (Instance Metadata Service) for the VM's system-assigned managed identity.
     
     .DESCRIPTION
     This function works reliably in SYSTEM context (Azure Run Command) without requiring any external tools or user session.
     IMDS is always available on Azure VMs and Azure Arc machines (IPs are reserved, routable only locally).
     
     .PARAMETER ResourceUri
     The Azure resource URI to request a token for (e.g., "https://vault.azure.net" for Key Vault).
     
     .OUTPUTS
     System.String - The OAuth2 access token.
     
     .EXAMPLE
     $token = Get-ManagedIdentityToken -ResourceUri "https://vault.azure.net"
     #>
     param(
         [Parameter(Mandatory = $true)]
         [string]$ResourceUri
     )
     
     try {
         Log "Requesting managed identity token from IMDS for resource: $ResourceUri"
         Log "IMDS endpoint: $ImdsTokenUri with api-version=$ImdsApiVersion"
         
         # IMDS requires the 'Metadata' header set to 'true' for security (prevents SSRF attacks from user code)
         $headers = @{
             Metadata = "true"
         }
         
         # URI must specify the resource we're requesting a token for
         $tokenUri = "$ImdsTokenUri`?api-version=$ImdsApiVersion&resource=$([System.Uri]::EscapeDataString($ResourceUri))"
         
         $response = Invoke-RestMethod -Uri $tokenUri -Method Get -Headers $headers -TimeoutSec 10
         
         if (-not $response.access_token) {
             Error-Exit "IMDS returned a response but no access_token field. Response: $($response | ConvertTo-Json)"
         }
         
         Log "Successfully obtained managed identity token from IMDS."
         return $response.access_token
     }
     catch {
         # Extract detailed HTTP error information for better diagnostics
         $statusCode = "Unknown"
         $responseBody = ""
         
         if ($_.Exception -is [System.Net.WebException]) {
             $webEx = $_.Exception
             if ($webEx.Response) {
                 $statusCode = [int]$webEx.Response.StatusCode
                 try {
                     $reader = New-Object System.IO.StreamReader($webEx.Response.GetResponseStream())
                     $responseBody = $reader.ReadToEnd()
                     $reader.Close()
                 } catch {
                     $responseBody = "(Unable to read response body)"
                 }
             }
         }
         
         $errorDetails = "HTTP Status: $statusCode"
         if ($responseBody) {
             $errorDetails += " | Response Body: $responseBody"
         }
         
         Error-Exit "Failed to obtain managed identity token from IMDS. $errorDetails

Common causes of IMDS token request failures:
 - Invalid or unsupported api-version parameter (must be 2018-02-01 or later)
 - Malformed resource URI or query string encoding
 - Missing or incorrect 'Metadata: true' header
 - System-assigned managed identity not configured on the host
 - Managed identity lacks required RBAC role on the target resource

Request details: $tokenUri
Exception: $($_.Exception.Message)"
     }
 }

function Get-KeyVaultSecret {
    <#
    .SYNOPSIS
    Retrieves a secret from Azure Key Vault using the REST API and a managed identity token.
    
    .DESCRIPTION
    Uses the Azure Key Vault REST API (no Azure CLI required) to fetch a secret value.
    This works reliably in SYSTEM context and is more resilient than depending on external tools.
    
    .PARAMETER KeyVaultName
    The name of the Azure Key Vault (NOT the full URI).
    
    .PARAMETER SecretName
    The name of the secret to retrieve.
    
    .PARAMETER AccessToken
    The OAuth2 access token from the managed identity.
    
    .OUTPUTS
    System.String - The secret value (typically base64-encoded PFX for certificates).
    
    .EXAMPLE
    $token = Get-ManagedIdentityToken -ResourceUri "https://vault.azure.net"
    $secretValue = Get-KeyVaultSecret -KeyVaultName "my-vault" -SecretName "my-cert" -AccessToken $token
    #>
    param(
        [Parameter(Mandatory = $true)]
        [string]$KeyVaultName,
        
        [Parameter(Mandatory = $true)]
        [string]$SecretName,
        
        [Parameter(Mandatory = $true)]
        [string]$AccessToken
    )
    
    try {
        Log "Retrieving secret from Key Vault: $KeyVaultName/$SecretName"
        
        # Key Vault REST API endpoint
        $secretUri = "https://$KeyVaultName.vault.azure.net/secrets/$SecretName`?api-version=$KeyVaultApiVersion"
        
        # Authorization header with Bearer token
        $headers = @{
            Authorization = "Bearer $AccessToken"
        }
        
        $response = Invoke-RestMethod -Uri $secretUri -Method Get -Headers $headers -TimeoutSec 10
        
        if (-not $response.value) {
            Error-Exit "Key Vault API returned a response but no 'value' field for secret '$SecretName'. This may indicate the secret doesn't exist or is in a deleted state. Response: $($response | ConvertTo-Json)"
        }
        
        Log "Successfully retrieved secret from Key Vault."
        return $response.value
    }
    catch {
        $errorMessage = $_.Exception.Message
        
        # Provide better diagnostics for common failures
        if ($errorMessage -match "403|Forbidden") {
            Error-Exit "Access denied (403) retrieving secret from Key Vault '$KeyVaultName'. The managed identity does not have 'Key Vault Secrets User' role on this vault. Configure RBAC on the Key Vault to grant this role to the VM's system-assigned managed identity."
        }
        elseif ($errorMessage -match "404|NotFound") {
            Error-Exit "Secret not found (404) in Key Vault '$KeyVaultName'. Check that the secret name '$SecretName' is correct and exists."
        }
        else {
            Error-Exit "Failed to retrieve secret from Key Vault: $errorMessage"
        }
    }
}

# ============================================================================
# MAIN
# ============================================================================
# Wrapped in try/catch so ANY unexpected terminating error (e.g. token fetch failure, a WebAdministration
# cmdlet throwing) always results in an explicit, non-zero `exit` call — without this, an uncaught
# exception unwinds the script without ever reaching an `exit` statement, which some Run Command
# hosts then report as no exit code at all ("(none)") instead of a failure.
try {
    Log "Starting SSL certificate renewal..."

    New-Item -ItemType Directory -Force -Path $MarkerDir | Out-Null

    # Fetch managed identity access token from IMDS (works reliably in SYSTEM context)
    Log "Authenticating to Azure via Managed Identity..."
    $accessToken = Get-ManagedIdentityToken -ResourceUri "https://vault.azure.net"

    # Fetch PFX from Key Vault using REST API (no external tools needed)
    Log "Retrieving certificate from Key Vault: $KeyVault/$CertName"
    $base64Pfx = Get-KeyVaultSecret -KeyVaultName $KeyVault -SecretName $CertName -AccessToken $accessToken
    
    if ([string]::IsNullOrWhiteSpace($base64Pfx)) {
        Error-Exit "Key Vault secret '$CertName' returned an empty value. The secret may not be properly configured."
    }

    $pfxBytes = [Convert]::FromBase64String($base64Pfx)

    # Load the certificate (no password - Key Vault's PFX secret value is unencrypted) purely to read
    # its thumbprint before deciding whether anything needs to change.
    $keyStorageFlags = [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]"MachineKeySet,PersistKeySet,Exportable"
    $newCert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($pfxBytes, "", $keyStorageFlags)
    $newThumbprint = $newCert.Thumbprint

    Log "Certificate thumbprint from Key Vault: $newThumbprint"

    # ========================================================================
    # Ground-truth check: is the certificate already correctly installed and bound?
    # ========================================================================
    
    $certState = Get-CertificateState -Thumbprint $newThumbprint
    $bindingState = Get-BindingState -SiteName $SiteName -ExpectedThumbprint $newThumbprint -HostName $HostName

    Log "Certificate store state: Exists=$($certState.Exists) HasPrivateKey=$($certState.HasPrivateKey)"
    Log "Binding state: BindingCount=$($bindingState.BindingCount) AllMatch=$($bindingState.AllMatch)"

    if ($certState.Exists -and $certState.HasPrivateKey -and $bindingState.AllMatch) {
        # The certificate is already correctly installed and bound to all HTTPS bindings.
        # This is a skip — no installation needed.
        Log "No new certificate detected - no action needed."
        Emit-Result -Status "SKIPPED" -Thumbprint $newThumbprint -SiteName $SiteName -HostName $HostName `
            -BindingCount $bindingState.BindingCount -ReasonCode "no-change-needed"
        exit 0
    }

    Log "Certificate needs installation or binding update..."

    # If the cert doesn't exist in the store, install it.
    if (-not $certState.Exists) {
        Log "Installing certificate into LocalMachine\My store..."
        try {
            $store = New-Object System.Security.Cryptography.X509Certificates.X509Store("My", "LocalMachine")
            $store.Open("ReadWrite")
            $store.Add($newCert)
            $store.Close()
            Log "Certificate installed successfully."
        } catch {
            Log "Error: Failed to install certificate: $($_.Exception.Message)"
            Emit-Result -Status "FAILED" -Thumbprint $newThumbprint -SiteName $SiteName -HostName $HostName `
                -BindingCount 0 -ReasonCode "install-failed"
            exit 1
        }
    } else {
        Log "Certificate already exists in store; proceeding to binding update."
    }

    # Now bind (or re-bind) the certificate to all HTTPS bindings on the site.
    Log "Importing WebAdministration module..."
    try {
        Import-Module WebAdministration -ErrorAction Stop
    } catch {
        Log "Error: Failed to import WebAdministration module: $($_.Exception.Message)"
        Emit-Result -Status "FAILED" -Thumbprint $newThumbprint -SiteName $SiteName -HostName $HostName `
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
            Emit-Result -Status "FAILED" -Thumbprint $newThumbprint -SiteName $SiteName -HostName $HostName `
                -BindingCount 0 -ReasonCode "binding-creation-failed"
            exit 1
        }
        $allBindings = Get-WebBinding -Name $SiteName -Protocol "https"
        $bindings = if ([string]::IsNullOrEmpty($HostName)) { $allBindings } else { $allBindings | Where-Object { (Get-BindingHostHeader -BindingInformation $_.bindingInformation) -eq $HostName } }
    }

    if (-not $bindings) {
        Log "Error: No HTTPS binding found and automatic creation failed."
        Emit-Result -Status "FAILED" -Thumbprint $newThumbprint -SiteName $SiteName -HostName $HostName `
            -BindingCount 0 -ReasonCode "binding-creation-failed"
        exit 1
    }

    # Ensure bindings is always iterable
    if ($bindings -isnot [System.Array]) {
        $bindings = @($bindings)
    }

    $bindingCount = $bindings.Count
    Log "Binding $bindingCount HTTPS binding(s) to certificate $newThumbprint..."

    foreach ($binding in $bindings) {
        $endpoint = Get-BindingEndpoint -BindingInformation $binding.bindingInformation
        try {
            $binding.AddSslCertificate($newThumbprint, "my")
            Log "Bound binding ($($endpoint.IpAddress):$($endpoint.Port)) to certificate."
        } catch {
            Log "Warning: Failed to bind certificate to binding ($($endpoint.IpAddress):$($endpoint.Port)): $($_.Exception.Message)"
        }
    }

    # ========================================================================
    # POST-INSTALL VERIFICATION: Re-read actual machine state
    # ========================================================================
    
    Log "Performing post-install verification..."
    
    # Re-fetch bindings fresh to ensure we're reading live IIS state, not stale in-memory objects
    # after AddSslCertificate() modifications.
    $bindingsAfterUpdate = Get-WebBinding -Name $SiteName -Protocol "https" -ErrorAction SilentlyContinue
    if ($bindingsAfterUpdate -and $bindingsAfterUpdate -isnot [System.Array]) {
        $bindingsAfterUpdate = @($bindingsAfterUpdate)
    }
    
    # Extended delay to allow IIS AppCmd and HTTP Service config store to sync the new certificate binding.
    # 500ms may be insufficient when the HTTP API cache is heavily used; 1.5 seconds provides reliable propagation.
    Start-Sleep -Milliseconds 1500
    
    # Explicitly flush the HTTP Service SSL certificate cache to ensure netsh queries read the latest state
    try {
        $flushOutput = netsh http flush configgroup 2>&1
        Log "HTTP Service cache flushed."
    } catch {
        Log "Warning: Could not flush HTTP Service cache, but continuing: $($_.Exception.Message)"
    }

    $postInstallCertState = Get-CertificateState -Thumbprint $newThumbprint
    $postInstallBindingState = Get-BindingState -SiteName $SiteName -ExpectedThumbprint $newThumbprint -HostName $HostName

    Log "Post-install certificate state: Exists=$($postInstallCertState.Exists) HasPrivateKey=$($postInstallCertState.HasPrivateKey)"
    Log "Post-install binding state: BindingCount=$($postInstallBindingState.BindingCount) AllMatch=$($postInstallBindingState.AllMatch)"

    if (-not $postInstallCertState.Exists -or -not $postInstallCertState.HasPrivateKey) {
        Log "Error: Certificate was not found in store after installation."
        Emit-Result -Status "FAILED" -Thumbprint $newThumbprint -SiteName $SiteName -HostName $HostName `
            -BindingCount $postInstallBindingState.BindingCount -ReasonCode "verification-cert-missing"
        exit 1
    }

    if (-not $postInstallBindingState.AllMatch) {
        Log "Error: Not all HTTPS bindings are correctly bound to the expected certificate."
        Log "Bound thumbprints: $($postInstallBindingState.BoundThumbprints -join ', ')"
        Log "Expected thumbprint: $($postInstallBindingState.ExpectedThumbprint)"
        Emit-Result -Status "FAILED" -Thumbprint $newThumbprint -SiteName $SiteName -HostName $HostName `
            -BindingCount $postInstallBindingState.BindingCount -ReasonCode "verification-binding-mismatch"
        exit 1
    }

    # Success! Certificate is installed and all bindings are correct.
    Log "Post-install verification successful."

    # Best-effort cleanup of the previous certificate so the store doesn't accumulate one entry per
    # renewal - non-fatal if it's still referenced elsewhere (e.g. manually bound to another site).
    $previousThumbprint = $null
    if (Test-Path $ThumbprintMarkerPath) {
        $previousThumbprint = (Get-Content $ThumbprintMarkerPath -Raw).Trim()
    }

    if ($previousThumbprint -and $previousThumbprint -ne $newThumbprint) {
        try {
            Log "Attempting cleanup of previous certificate ($previousThumbprint)..."
            Remove-Item -Path "Cert:\LocalMachine\My\$previousThumbprint" -Force -ErrorAction Stop
            Log "Previous certificate removed successfully."
        } catch {
            Log "Could not remove previous certificate ($previousThumbprint) from the store: $($_.Exception.Message)"
        }
    }

    # Update marker file for audit/cleanup on next run (not used for skip decision anymore)
    Set-Content -Path $ThumbprintMarkerPath -Value $newThumbprint -NoNewline
    Log "Marker file updated for audit."

    Log "Certificate updated and IIS binding(s) refreshed."
    Emit-Result -Status "SUCCEEDED" -Thumbprint $newThumbprint -SiteName $SiteName -HostName $HostName `
        -BindingCount $postInstallBindingState.BindingCount -ReasonCode "new-cert-installed"
    Log "Certificate renewal completed."
    exit 0
}
catch {
    # Catch-all for ANY unhandled error — ensure exit code is always set
    $errorMsg = "Unhandled error during certificate renewal: $($_.Exception.Message). Stack: $($_.ScriptStackTrace)"
    Log "Error: $errorMsg"
    Emit-Result -Status "FAILED" -Thumbprint "" -SiteName $SiteName -HostName $HostName `
        -BindingCount 0 -ReasonCode "unhandled-exception"
    Error-Exit $errorMsg
}
finally {
    # Ensure we ALWAYS set an exit code, even if something catastrophic happens
    # If we reach here without having called exit, set a generic failure code
    if ($? -eq $false) {
        exit 1
    }
}

# Explicit exit 0 to guarantee successful completion sets exit code.
# If any error path above was taken, this line is never reached (due to exit 1 calls).
# This ensures Azure runCommand always receives a numeric exit code (0 or 1).
exit 0
