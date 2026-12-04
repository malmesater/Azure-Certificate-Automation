#Requires -Modules Microsoft.Graph.Beta.Applications, Az.Accounts, Az.KeyVault

<#
.SYNOPSIS
    Rotates SSL certificates for Microsoft Entra Application Proxy apps that use custom domains.

.DESCRIPTION
    Key Vault and the App Proxy apps can live in two DIFFERENT Entra tenants, so the script uses two separate
    app registrations - one per tenant - each authenticating with its own client secret:

      1. Connects to Microsoft Graph in the App Proxy tenant, and to Azure/Key Vault in the vault's tenant,
         using two app registrations + client secrets (app-only, no interactive sign-in).
      2. Retrieves all App Proxy apps (service principals tagged "WindowsAzureActiveDirectoryOnPremApp") and
         their custom domain (ExternalUrl) plus the currently installed certificate thumbprint.
      3. Groups the apps by domain (multiple apps can share the same domain/certificate).
      4. For each domain: looks up the matching certificate in Key Vault (via naming convention or an explicit
         mapping) and compares its thumbprint against what's currently installed on the apps.
      5. If Key Vault has a newer certificate: retrieves the certificate's private key from Key Vault, re-packages
         it as a PFX protected with a freshly generated random password (Entra requires a real password on the
         PFX - it doesn't accept an empty one), and uploads that PFX + password to EVERY app in the domain group
         via Microsoft Graph (onPremisesPublishing). The password only ever exists in memory for the duration of
         one upload call and is never written to disk, logged, or displayed.
      6. Writes a summary to the console + CSV (the CSV never contains the password, only thumbprints).

.PARAMETER GraphTenantId
    Tenant ID of the tenant where the App Proxy applications live.

.PARAMETER GraphClientId
    App ID of the app registration (in the App Proxy tenant) used to authenticate against Microsoft Graph.

.PARAMETER GraphClientSecret
    Client secret for the Graph app registration, as a SecureString.

.PARAMETER VaultTenantId
    Tenant ID of the tenant where the Key Vault lives.

.PARAMETER VaultClientId
    App ID of the app registration (in the Key Vault tenant) used to authenticate against Azure/Key Vault.
    Not used when -VaultInteractiveLogin is specified.

.PARAMETER VaultClientSecret
    Client secret for the Key Vault app registration, as a SecureString. Not used when -VaultInteractiveLogin
    is specified.

.PARAMETER VaultInteractiveLogin
    Switch. Instead of the Key Vault app registration, sign in interactively (browser/device code) with your
    own admin account against the Key Vault tenant. Handy for quick testing - the app registration is still
    the recommended way to run this unattended/in production, so keep it configured for real runs.
    Your admin account needs at least "Key Vault Secrets User" on the vault, same as the app registration would.

.PARAMETER KeyVaultName
    Name of the Key Vault holding the new certificates.

.PARAMETER DomainCertificateMap
    Optional hashtable mapping custom domain -> Key Vault certificate name, e.g.:
        @{ "expenses.contoso.com" = "wildcard-contoso-com" }
    Domains not present in the map fall back to the naming convention in Get-KeyVaultCertificateNameForDomain.

.PARAMETER WildcardCertificateName
    Optional. Name of a wildcard/fallback certificate in Key Vault (e.g. "wildcard-malmesater-cloud"). If a
    domain has no domain-specific certificate match in Key Vault (neither via -DomainCertificateMap nor the
    naming convention), the script falls back to this certificate instead of skipping the domain. Leave unset
    to keep the old behavior of skipping domains with no matching certificate.

.PARAMETER ExpiryWarningDays
    Number of days before expiry to flag as a warning in the summary (doesn't affect rotation logic). Default 30.

.PARAMETER OutputPath
    Folder where the CSV report is saved. Default: current folder.

.PARAMETER WhatIf
    Runs the script in simulation mode - shows what would be rotated without actually updating any app.

.EXAMPLE
    $graphSecret = Read-Host -AsSecureString "Graph app client secret"
    $vaultSecret = Read-Host -AsSecureString "Key Vault app client secret"
    .\Invoke-AppProxyCertRotation.ps1 `
        -GraphTenantId "aaaa-app-proxy-tenant" -GraphClientId "bbbb" -GraphClientSecret $graphSecret `
        -VaultTenantId "cccc-vault-tenant"     -VaultClientId "dddd" -VaultClientSecret $vaultSecret `
        -KeyVaultName "kv-malmesater-prod" -WhatIf

.EXAMPLE
    # Quick testing: keep the Graph app registration, but sign in with your own admin account against the
    # Key Vault tenant instead of the Vault app registration.
    $graphSecret = Read-Host -AsSecureString "Graph app client secret"
    .\Invoke-AppProxyCertRotation.ps1 `
        -GraphTenantId "aaaa-app-proxy-tenant" -GraphClientId "bbbb" -GraphClientSecret $graphSecret `
        -VaultTenantId "cccc-vault-tenant" -VaultInteractiveLogin `
        -KeyVaultName "kv-malmesater-prod" -WhatIf

.NOTES
    ===========================================================================
    TWO TENANTS, TWO APP REGISTRATIONS
    ===========================================================================
    Since the Key Vault and the App Proxy apps live in different tenants, a single app registration cannot
    reach both (an app registration - and its client secret - is native to one home tenant; it can only be
    granted delegated/application permissions to resources in OTHER tenants via multi-tenant consent, which
    Graph app-only permissions and Key Vault RBAC don't support cleanly for this scenario). Use two separate,
    single-tenant app registrations instead:

    1) "Graph app" - registered in the App Proxy TENANT
       Application permissions (app-only, require admin consent in that tenant):
         - Application.Read.All
               Needed to enumerate service principals / app registrations (Get-MgBetaServicePrincipal,
               Get-MgBetaApplication) and read the current onPremisesPublishing configuration.
         - Application.ReadWrite.All
               Needed to write back the new certificate (onPremisesPublishing.verifiedCustomDomainKeyCredential)
               on app registrations that this account does NOT own itself. App Proxy apps are usually created
               by different admins via the portal, so in most environments Application.ReadWrite.OwnedBy alone
               is NOT enough.

         Lower-privilege alternative (if feasible): add this app's service principal as an explicit "Owner" on
         all App Proxy apps, then Application.ReadWrite.OwnedBy can replace Application.ReadWrite.All.

    2) "Vault app" - registered in the KEY VAULT TENANT
       Azure Key Vault RBAC (data plane), assigned on the vault under Access control (IAM):
         - "Key Vault Secrets User" (Microsoft.KeyVault/vaults/secrets/getSecret/action + readMetadata)
               Sufficient for the entire flow: the script retrieves the certificate's PFX blob via the secret
               endpoint (where Key Vault stores the full PFX including the private key) and then reads the
               thumbprint/expiry locally via X509Certificate2 - i.e. NO separate "certificates/get" permission
               is needed.

         Do NOT assign "Key Vault Certificates Officer" or similar write permissions - they aren't needed for
         rotation/reading and only increase the attack surface if the secret leaks.

       For quick testing, -VaultInteractiveLogin lets you sign in with your own admin account instead of the
       Vault app registration - just make sure that account also has "Key Vault Secrets User" on the vault.
       Keep the app registration configured and use it for real/unattended runs; interactive login is a
       convenience for trying things out, not a replacement.

    Minimum reasonable permission set, summarized:
      Graph app  (App Proxy tenant): Application.Read.All, Application.ReadWrite.All (or ReadWrite.OwnedBy)
      Vault app  (Key Vault tenant): Key Vault Secrets User (on the specific vault, not the whole subscription)

    ===========================================================================
    PFX PASSWORD
    ===========================================================================
    Entra requires a real (non-empty) password on the PFX for verifiedCustomDomainKeyCredential/
    verifiedCustomDomainPasswordCredential - an empty password is rejected. Certificates pulled out of Key
    Vault via the secret endpoint come back password-less, so the script generates a cryptographically random
    password per domain, re-exports the certificate as a new PFX protected with that password, uploads both to
    Entra, and then discards the password. It is never logged, written to the CSV report, or displayed on screen.
    ===========================================================================
    ===========================================================================
    WHY A RAW TOKEN CALL INSTEAD OF Connect-MgGraph -ClientSecretCredential
    ===========================================================================
    Az.Accounts and Microsoft.Graph.Authentication each ship their own copy of Azure.Identity/Azure.Core.
    Loading both modules in the same PowerShell session (which this script needs, since Graph and Key Vault
    are touched in one run) can leave a mismatched version loaded, and calling
    Connect-MgGraph -ClientSecretCredential then fails with an error like "Entry point was not found" -
    restarting the session doesn't reliably fix this if module versions on disk are out of sync between the
    two SDKs. To sidestep this entirely, the script acquires its own access token via a plain
    Invoke-RestMethod call to the OAuth2 token endpoint and passes it to Connect-MgGraph -AccessToken, which
    has no Azure.Identity dependency at all.
    ===========================================================================
#>

[CmdletBinding(SupportsShouldProcess = $true, DefaultParameterSetName = 'VaultServicePrincipal')]
param(
    [Parameter(Mandatory = $true)]
    [string]$GraphTenantId,

    [Parameter(Mandatory = $true)]
    [string]$GraphClientId,

    [Parameter(Mandatory = $true)]
    [System.Security.SecureString]$GraphClientSecret,

    [Parameter(Mandatory = $true, ParameterSetName = 'VaultServicePrincipal')]
    [Parameter(Mandatory = $true, ParameterSetName = 'VaultInteractive')]
    [string]$VaultTenantId,

    [Parameter(Mandatory = $true, ParameterSetName = 'VaultServicePrincipal')]
    [string]$VaultClientId,

    [Parameter(Mandatory = $true, ParameterSetName = 'VaultServicePrincipal')]
    [System.Security.SecureString]$VaultClientSecret,

    [Parameter(Mandatory = $true, ParameterSetName = 'VaultInteractive')]
    [switch]$VaultInteractiveLogin,

    [Parameter(Mandatory = $true)]
    [string]$KeyVaultName,

    [Parameter(Mandatory = $false)]
    [hashtable]$DomainCertificateMap = @{},

    [Parameter(Mandatory = $false)]
    [string]$WildcardCertificateName,

    [Parameter(Mandatory = $false)]
    [int]$ExpiryWarningDays = 30,

    [Parameter(Mandatory = $false)]
    [string]$OutputPath = (Get-Location).Path
)

$ErrorActionPreference = "Stop"
$results = [System.Collections.Generic.List[object]]::new()

function Write-Log {
    param([string]$Message, [ValidateSet("Info","Warn","Error","Success")][string]$Level = "Info")
    $color = switch ($Level) {
        "Info"    { "Cyan" }
        "Warn"    { "Yellow" }
        "Error"   { "Red" }
        "Success" { "Green" }
    }
    Write-Host "[$(Get-Date -Format 'HH:mm:ss')] $Message" -ForegroundColor $color
}

function Get-KeyVaultCertificateNameForDomain {
    param([string]$Domain, [hashtable]$Map)

    if ($Map.ContainsKey($Domain)) {
        return $Map[$Domain]
    }

    # Fallback convention: domain -> KV-safe name, dots become hyphens.
    # Example: expenses.contoso.com -> expenses-contoso-com
    return ($Domain -replace '\.', '-')
}

function Get-GraphAccessToken {
    # Acquires an app-only access token via a raw REST call to the OAuth2 token endpoint, deliberately
    # avoiding Connect-MgGraph -ClientSecretCredential. That parameter relies on Azure.Identity, which both
    # Az.Accounts and Microsoft.Graph.Authentication ship their own (sometimes mismatched) copies of - when
    # both modules are loaded in one session this can throw "Entry point was not found" for ClientSecretCredential.
    # A plain Invoke-RestMethod call has no such dependency and works regardless of which Az/Graph module
    # versions happen to be loaded.
    param(
        [Parameter(Mandatory = $true)][string]$TenantId,
        [Parameter(Mandatory = $true)][string]$ClientId,
        [Parameter(Mandatory = $true)][System.Security.SecureString]$ClientSecret
    )

    $plainSecret = [System.Net.NetworkCredential]::new("", $ClientSecret).Password

    $body = @{
        client_id     = $ClientId
        scope         = "https://graph.microsoft.com/.default"
        client_secret = $plainSecret
        grant_type    = "client_credentials"
    }

    $response = Invoke-RestMethod -Method Post `
        -Uri "https://login.microsoftonline.com/$TenantId/oauth2/v2.0/token" `
        -Body $body -ContentType "application/x-www-form-urlencoded"

    $plainSecret = $null
    return $response.access_token
}

function New-RandomPfxPassword {
    # Generates a cryptographically random password, used once to protect a re-exported PFX in memory.
    # Never shown, logged, or persisted anywhere.
    param([int]$Length = 32)

    $chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%^&*-_=+".ToCharArray()
    $bytes = [byte[]]::new($Length)
    [System.Security.Cryptography.RandomNumberGenerator]::Fill($bytes)

    $passwordChars = for ($i = 0; $i -lt $Length; $i++) { $chars[$bytes[$i] % $chars.Length] }
    return -join $passwordChars
}

# ---------------------------------------------------------------------------
# 1. Authentication - two separate app registrations, one per tenant
# ---------------------------------------------------------------------------

Write-Log "Connecting to Microsoft Graph in the App Proxy tenant ($GraphTenantId)..." -Level Info
$graphAccessToken = Get-GraphAccessToken -TenantId $GraphTenantId -ClientId $GraphClientId -ClientSecret $GraphClientSecret
Connect-MgGraph -AccessToken (ConvertTo-SecureString $graphAccessToken -AsPlainText -Force) -NoWelcome
$graphAccessToken = $null
Import-Module Microsoft.Graph.Beta.Applications -ErrorAction Stop

Write-Log "Connecting to Azure in the Key Vault tenant ($VaultTenantId)..." -Level Info
if ($PSCmdlet.ParameterSetName -eq 'VaultInteractive') {
    # Testing/convenience path - signs in interactively with your own admin account.
    # -WhatIf:$false forces this to actually run even when the script itself is invoked with -WhatIf -
    # logging in isn't the guarded action, only the certificate upload later on is.
    Connect-AzAccount -TenantId $VaultTenantId -WhatIf:$false | Out-Null
}
else {
    $vaultCredential = [System.Management.Automation.PSCredential]::new($VaultClientId, $VaultClientSecret)
    Connect-AzAccount -ServicePrincipal -TenantId $VaultTenantId -Credential $vaultCredential -WhatIf:$false | Out-Null
}

# ---------------------------------------------------------------------------
# 2. Enumerate App Proxy apps, their custom domain and current certificate
# ---------------------------------------------------------------------------

Write-Log "Retrieving App Proxy service principals..." -Level Info
$appProxyServicePrincipals = Get-MgBetaServicePrincipal -Top 100000 -All |
    Where-Object { $_.Tags -contains "WindowsAzureActiveDirectoryOnPremApp" }

Write-Log "Found $($appProxyServicePrincipals.Count) App Proxy apps. Reading publishing configuration..." -Level Info

$appProxyApps = [System.Collections.Generic.List[object]]::new()

foreach ($sp in $appProxyServicePrincipals) {

    $app = Get-MgBetaApplication -Filter "appId eq '$($sp.AppId)'" -ErrorAction SilentlyContinue
    if (-not $app) { continue }

    $appDetail = Get-MgBetaApplication -ApplicationId $app.Id -Property OnPremisesPublishing `
        -ErrorAction SilentlyContinue |
        Select-Object -ExpandProperty OnPremisesPublishing

    if (-not $appDetail) { continue }
    if ($appDetail.ExternalUrl -match "\.msappproxy\.net") { continue }  # no custom domain

    $domain = ([uri]$appDetail.ExternalUrl).Host
    $certMeta = $appDetail.VerifiedCustomDomainCertificatesMetadata

    $appProxyApps.Add([pscustomobject]@{
        DisplayName        = $sp.DisplayName
        AppId              = $sp.AppId
        ApplicationObjectId = $app.Id
        ExternalUrl        = $appDetail.ExternalUrl
        Domain             = $domain
        CurrentThumbprint  = $certMeta.Thumbprint
        CurrentExpiry      = $certMeta.ExpiryDate
    })
}

Write-Log "$($appProxyApps.Count) apps use custom domains." -Level Info

$domainGroups = $appProxyApps | Group-Object -Property Domain

# ---------------------------------------------------------------------------
# 3. For each unique domain: compare against Key Vault and rotate if needed
# ---------------------------------------------------------------------------

foreach ($group in $domainGroups) {

    $domain = $group.Name
    $appsForDomain = $group.Group
    $certName = Get-KeyVaultCertificateNameForDomain -Domain $domain -Map $DomainCertificateMap

    Write-Log "Domain: $domain (Key Vault cert: '$certName', $($appsForDomain.Count) app(s))" -Level Info

    # Retrieve the secret (PFX incl. private key)
    $usedCertName = $certName
    $pfxBase64 = $null

    try {
        $pfxBase64 = Get-AzKeyVaultSecret -VaultName $KeyVaultName -Name $certName -AsPlainText -ErrorAction Stop
    }
    catch {
        if ($WildcardCertificateName) {
            Write-Log "No domain-specific certificate '$certName' found for $domain. Falling back to wildcard '$WildcardCertificateName'." -Level Warn
            try {
                $usedCertName = $WildcardCertificateName
                $pfxBase64 = Get-AzKeyVaultSecret -VaultName $KeyVaultName -Name $WildcardCertificateName -AsPlainText -ErrorAction Stop
            }
            catch {
                Write-Log "Wildcard certificate '$WildcardCertificateName' also not found in Key Vault '$KeyVaultName'. Skipping $domain." -Level Warn
                foreach ($a in $appsForDomain) {
                    $results.Add([pscustomobject]@{
                        Domain        = $domain
                        App           = $a.DisplayName
                        AppId         = $a.AppId
                        Status        = "SkippedNoCertInKeyVault"
                        OldThumbprint = $a.CurrentThumbprint
                        NewThumbprint = $null
                        NewExpiry     = $null
                    })
                }
                continue
            }
        }
        else {
            Write-Log "No certificate '$certName' found in Key Vault '$KeyVaultName' for domain $domain. Skipping." -Level Warn
            foreach ($a in $appsForDomain) {
                $results.Add([pscustomobject]@{
                    Domain        = $domain
                    App           = $a.DisplayName
                    AppId         = $a.AppId
                    Status        = "SkippedNoCertInKeyVault"
                    OldThumbprint = $a.CurrentThumbprint
                    NewThumbprint = $null
                    NewExpiry     = $null
                })
            }
            continue
        }
    }

    # Load certificate locally
    $pfxBytes = [Convert]::FromBase64String($pfxBase64)
    $cert = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new(
        $pfxBytes, 
        "", 
        [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::Exportable
    )

    $daysToExpiry = ($cert.NotAfter - (Get-Date)).Days
    if ($daysToExpiry -le $ExpiryWarningDays) {
        Write-Log "NOTE: Certificate for $domain (using '$usedCertName') expires in $daysToExpiry days ($($cert.NotAfter))." -Level Warn
    }

    # Re-export PFX protected with a fresh random password for Microsoft Graph
    $pfxPassword = New-RandomPfxPassword
    $ssPassword = ConvertTo-SecureString $pfxPassword -AsPlainText -Force
    $pfxWithPasswordBytes = $cert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $ssPassword)
    $pfxWithPasswordBase64 = [Convert]::ToBase64String($pfxWithPasswordBytes)

    foreach ($appEntry in $appsForDomain) {

        if ($appEntry.CurrentThumbprint -eq $cert.Thumbprint) {
            Write-Log "  $($appEntry.DisplayName): already up to date (thumbprint matches)." -Level Success
            $results.Add([pscustomobject]@{
                Domain        = $domain
                App           = $appEntry.DisplayName
                AppId         = $appEntry.AppId
                Status        = "AlreadyCurrent"
                OldThumbprint = $appEntry.CurrentThumbprint
                NewThumbprint = $cert.Thumbprint
                NewExpiry     = $cert.NotAfter
            })
            continue
        }

        $target = "$($appEntry.DisplayName) ($domain)"
        if ($PSCmdlet.ShouldProcess($target, "Upload new certificate (thumbprint $($cert.Thumbprint))")) {
            try {
                # Graph API App Proxy Body Schema
                $params = @{
                    onPremisesPublishing = @{
                        verifiedCustomDomainKeyCredential = @{
                            type  = "X509CertAndPassword"
                            value = $pfxWithPasswordBase64
                        }
                        verifiedCustomDomainPasswordCredential = @{
                            value = $pfxPassword
                        }
                    }
                }

                Update-MgBetaApplication -ApplicationId $appEntry.ApplicationObjectId -BodyParameter $params

                Write-Log "  $($appEntry.DisplayName): certificate updated ($($appEntry.CurrentThumbprint) -> $($cert.Thumbprint))." -Level Success
                $results.Add([pscustomobject]@{
                    Domain        = $domain
                    App           = $appEntry.DisplayName
                    AppId         = $appEntry.AppId
                    Status        = "Rotated"
                    OldThumbprint = $appEntry.CurrentThumbprint
                    NewThumbprint = $cert.Thumbprint
                    NewExpiry     = $cert.NotAfter
                })
            }
            catch {
                $errMessage = $_.Exception.Message
                if ($_.Exception.InnerException) {
                    $errMessage = $_.Exception.InnerException.Message
                }
                Write-Log "  $($appEntry.DisplayName): ERROR during update - $errMessage" -Level Error
                $results.Add([pscustomobject]@{
                    Domain        = $domain
                    App           = $appEntry.DisplayName
                    AppId         = $appEntry.AppId
                    Status        = "Error: $errMessage"
                    OldThumbprint = $appEntry.CurrentThumbprint
                    NewThumbprint = $cert.Thumbprint
                    NewExpiry     = $cert.NotAfter
                })
            }
        }
    }

    # Resource Cleanup
    $cert.Dispose()
    $pfxPassword = $null
    $pfxWithPasswordBase64 = $null
    $pfxWithPasswordBytes = $null
}

# ---------------------------------------------------------------------------
# 4. Summary
# ---------------------------------------------------------------------------

$reportFile = Join-Path $OutputPath "AppProxyCertRotation_$(Get-Date -Format 'yyyyMMdd_HHmmss').csv"
$results | Export-Csv -Path $reportFile -NoTypeInformation -Encoding UTF8 -WhatIf:$false

Write-Log "Done. Report saved: $reportFile" -Level Success
$results | Format-Table Domain, App, Status, OldThumbprint, NewThumbprint -AutoSize

Disconnect-MgGraph | Out-Null
Disconnect-AzAccount | Out-Null
