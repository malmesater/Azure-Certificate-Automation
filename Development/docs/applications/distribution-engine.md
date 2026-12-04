# Distribution Engine Application

Complete reference for pushing certificates to Azure resources and Arc machines.

## Overview

The Distribution Engine is responsible for:
- **Pushing** renewed certificates to registered target platforms
- **Auto-binding** certificates to custom domains (when possible)
- **Monitoring** distribution status and retry logic
- **Managing** the target registry (which certificates go where)
- **Supporting** multiple target types (App Service, Front Door, Arc machines)

## How Distribution Works

### High-Level Flow

```
Certificate renewed/issued
  ↓
Distribution Engine triggered
  ↓
Query target registry: "Which targets use this cert?"
  ↓
For each target:
  1. Resolve target resource in Azure
  2. Transform certificate (PFX, JSON, shell script, etc.)
  3. Deploy to target using appropriate method
  4. Record result (success/failure/retry)
  ↓
Send notification (Slack/Teams/etc.)
```

## Supported Target Types

| Target | Method | Setup | Auto-Bind |
|--------|--------|-------|-----------|
| **Azure App Service** | Azure ARM API | App Service site | ✅ Yes (subdomains) |
| **Azure Front Door** | Azure ARM API | Front Door profile | ✅ Yes (subdomains) |
| **Azure Application Gateway** | Azure ARM API | Application Gateway + user-assigned identity | ❌ No |
| **Azure API Management** | Azure ARM API | API Management service + managed identity | ❌ No |
| **Azure Arc Linux** (0+ of Nginx/Apache2) | runCommand script, one per configured service | Arc machine + manual vhost config | ❌ No |
| **Azure Arc Windows** (0+ of IIS/Apache2/RD Gateway/RDS deployment) | runCommand script, one per configured service | Arc machine + manual IIS/vhost config | ❌ No |
| **Azure VM Windows** (0+ of IIS/Apache2/RD Gateway/RDS deployment) | runCommand script, one per configured service | Azure VM + manual IIS/vhost config | ❌ No |

**See:** [Setup Guides](../../../Deployment/docs/setup/README.md) for detailed installation/access setup per target.

## Target Registry

### What It Is

A table in Azure Storage tracking:
- Which certificates are deployed to which targets
- Last deployment status
- Deployment timestamps
- Custom configuration per target

### Where It Lives

```
Storage Account: mcacrstore (or custom name)
Table: distributionTargets
```

### Adding a Target

1. Open web UI
2. Go to **Automation** page
3. Click **+ Add Target**
4. Select certificate
5. Select target type
6. Fill target-specific fields (e.g., App Service name, Arc machine name)
7. Click **Save**

Target is now registered and will receive certificates on next renewal.

### Viewing Targets

```powershell
# Via Azure CLI
az storage entity query --table-name distributionTargets --account-name mcacrstore

# Via Web UI
Automation page → lists all targets + last run status
```

## Code Components

| Component | Location | Role |
|---|---|---|
| **CertificateDistributionOrchestrator** | [`Orchestration/CertificateDistributionOrchestrator.cs`](../../src/AutoCert.App/Functions/Orchestration/CertificateDistributionOrchestrator.cs) | Durable Functions orchestration |
| **DistributionRegistry** | [`Registry/TableStorageDistributionTargetRegistry.cs`](../../src/AutoCert.Distribution/Registry/TableStorageDistributionTargetRegistry.cs) | Target registry (Table Storage) |
| **AzureAppServiceDistributor** | [`AzureAppServiceDistributor.cs`](../../src/AutoCert.Distribution/AzureAppServiceDistributor.cs) | App Service target handler |
| **AzureFrontDoorDistributor** | [`AzureFrontDoorDistributor.cs`](../../src/AutoCert.Distribution/AzureFrontDoorDistributor.cs) | Front Door target handler |
| **AzureApplicationGatewayDistributor** | [`AzureApplicationGatewayDistributor.cs`](../../src/AutoCert.Distribution/AzureApplicationGatewayDistributor.cs) | Application Gateway target handler |
| **AzureApiManagementDistributor** | [`AzureApiManagementDistributor.cs`](../../src/AutoCert.Distribution/AzureApiManagementDistributor.cs) | API Management target handler |
| **AzureContainerAppsDistributor** | [`AzureContainerAppsDistributor.cs`](../../src/AutoCert.Distribution/AzureContainerAppsDistributor.cs) | Container Apps target handler |
| **AzureKubernetesDistributor** | [`AzureKubernetesDistributor.cs`](../../src/AutoCert.Distribution/AzureKubernetesDistributor.cs) | AKS target handler — manages a `SecretProviderClass` via the Kubernetes API, not ARM |
| **AzureArcLinuxDistributor** | [`AzureArcLinuxDistributor.cs`](../../src/AutoCert.Distribution/AzureArcLinuxDistributor.cs) | Arc Linux target handler — reloads whichever of Nginx/Apache2 are configured (0, 1, or both; see `LinuxServices`) |
| **AzureArcWindowsDistributor** | [`AzureArcWindowsDistributor.cs`](../../src/AutoCert.Distribution/AzureArcWindowsDistributor.cs) | Arc Windows target handler — reloads whichever of IIS/Apache2 are configured (0, 1, or both; see `WindowsServices`) |

## Azure App Service Distribution

### How It Works

```
Certificate updated in Key Vault
  ↓
Distribution Engine checks "which App Services use this cert?"
  ↓
For each App Service:
  1. Create Microsoft.Web/certificates resource linked to Key Vault
  2. List all hostnames bound to the App Service
  3. For each hostname matching certificate's DNS names:
     - Update SSL binding to reference new certificate
  4. Record result in target registry
```

### Custom Domain Auto-Bind

If certificate includes a domain not yet bound to the App Service:
1. Creates CNAME in Azure DNS (requires RBAC)
2. Creates domain verification record (`asuid.`)
3. Binds hostname to App Service
4. If fails, records error (manual bind needed)

### Requirements

- **App Service Plan:** Basic tier or higher (SNI bindings don't work on Free/Shared)
- **RBAC:** Bot needs `Contributor` role on the App Service
- **DNS:** For auto-bind, Azure DNS zone + `DNS Zone Contributor` role

## Azure Front Door Distribution

Similar to App Service, but:
- Creates `Microsoft.Cdn/profiles/secrets` instead of `Microsoft.Web/certificates`
- Uses `_dnsauth.` verification records instead of `asuid.`
- Requires `endpoint` and `route` names on registration

## Azure API Management Distribution

Applying a hostname configuration change is a **service infrastructure operation** — Microsoft's
own docs warn it can take 15 minutes or longer (observed up to ~80 minutes in practice), during
which no other infrastructure change (scaling, VNet config, etc.) can be made on the service.
Gateway traffic keeps serving throughout; only other infrastructure changes are blocked.

- **`keyVaultReference`** (default): links the hostname configuration to a versionless Key Vault
  secret URI, same idea as Application Gateway's equivalent mode. Once linked, API Management
  syncs new certificate versions on its own (documented as up to 1-2 days, no ARM operation
  required) — since renewal runs ~30 days before expiry, that lag is never a concern. This
  distributor therefore does **nothing** on a routine rotation: no PATCH, no infrastructure
  lockout. The lockout is only paid once, at first bind or an actual configuration change.
- **`pfx`**: the bot embeds PFX bytes directly into the hostname configuration, same trade-off as
  Application Gateway's `pfx` source (no service-side identity/RBAC needed) — but unlike
  Application Gateway, API Management has no separate certificate sub-resource, so this source
  pays the infrastructure-lockout PATCH on **every single rotation**.

Full detail: [API Management setup guide](../../../Deployment/docs/setup/api-management/README.md).

## Azure Arc Distribution

### Extension + Run Command (Push)

Certificate delivery on both OSes goes through the official Azure Key Vault VM extension, not a
bot-authored fetch script — the bot never transmits certificate bytes:

1. Bot ensures the extension (`KeyVaultForLinux`/`KeyVaultForWindows`) is installed on the machine
   and observes this certificate's Key Vault secret URI, bumping its `forceUpdateTag` so it
   re-syncs promptly rather than waiting for the next scheduled poll.
2. The extension itself downloads the certificate directly from Key Vault, using the machine's own
   managed identity — no ARM control-plane transmission, no bot-side Key Vault fetch.
3. Bot triggers `Microsoft.HybridCompute/machines/runCommands` with a small follow-up script, once
   per configured service on both OSes — Linux via the target's `services` parameter
   (`LinuxServices.ResolveServices`, 0+ of Nginx/Apache2), Windows via the same parameter
   (`WindowsServices.ResolveServices`, 0+ of IIS/Apache2/RD Gateway/RDS deployment: IIS rebinds its site, RD Gateway selects the certificate and restarts TSGateway, an RDS deployment gets it on every role through its Connection Broker, Apache writes PEM
   files and restarts). Leaving every service unchecked is a valid, intended state — the extension
   alone keeps the certificate store up to date, with no `runCommand` at all.
   Every script that does run waits for the certificate it expects before acting: the IIS and Linux
   scripts wait for the extension to finish syncing, while the Apache-on-Windows script fetches from
   Key Vault directly and verifies the thumbprint it got matches what the bot expected.

**Pull (fallback):** the original standalone fetch-and-install scripts
(`agents/nginx/renew-cert.sh`, `agents/apache2/renew-cert.sh`, `agents/windows-iis/Renew-Cert.ps1`)
remain available to install manually as a cron job/systemd timer or Scheduled Task. They
authenticate to Key Vault themselves and don't depend on the extension at all — a genuine
independent option, not a backup for the push path specifically.

### Certificate Location

```
Linux (Nginx/Apache2):
  /var/lib/waagent/Microsoft.Azure.KeyVault.Store/<vault-name>.<cert-name>.pem    (full chain)
  /var/lib/waagent/Microsoft.Azure.KeyVault.Store/<vault-name>.<cert-name>.keyid  (private key)

Windows (IIS):
  Cert:\LocalMachine\My (looked up by thumbprint, then bound to the configured IIS site)

Windows (Apache2):
  C:\ProgramData\AutoCert\apache2\<cert-name>\fullchain.pem   (SSLCertificateFile)
  C:\ProgramData\AutoCert\apache2\<cert-name>\privkey.pem     (SSLCertificateKeyFile)
```

### Which Key Vault extension version a machine gets

The bot pins the extension's *major* version and lets Azure move the minor/patch
(`autoUpgradeMinorVersion` + `enableAutomaticUpgrade`):

| Machine | Version | Why |
| --- | --- | --- |
| Linux (VM and Arc) | `KeyVaultForLinux` 4.0 | The only line this bot's settings schema supports |
| Windows Server 2022 and newer | `KeyVaultForWindows` 4.0 | Chosen per machine from the Windows build Azure reports (10.0.20348 or higher) |
| Windows Server 2019 and older | `KeyVaultForWindows` 3.x | 4.0 doesn't install there |
| Windows, OS unknown | 3.x | Runs everywhere the extension is supported; used for a deallocated VM or an agent that hasn't reported |

A machine already on 4.x stays on it (Azure rejects extension downgrades). The two Windows lines
take different settings schemas (`KeyVaultExtensionSettings.BuildWindowsSecretsManagementSettingsJson`);
the observed-certificate list is read in either shape, so a machine moving from 3.x to 4.x keeps its
certificates.

### Why Apache on Windows doesn't use the extension's store copy

Every other target reads the certificate the Key Vault VM extension delivers. Apache on Windows
cannot, and this is a platform constraint rather than a design choice:

- `KeyVaultForWindows` imports the private key into `Cert:\LocalMachine\My` as a CNG key with
  `CngExportPolicies.None`. Verified live on Azure VMs — `X509Certificate2.Export(Pfx, …)` fails
  with *"Key not valid for use in specified state."*, and the extension's `secretsManagementSettings`
  schema exposes no setting that changes it.
- Apache on Windows is OpenSSL-based and `mod_ssl` reads PEM files. There is no supported path from
  a non-exportable CNG key to a PEM file.

So `agents/windows-apache2/Reload-Cert.ps1` fetches the PFX from Key Vault itself, over the
machine's own managed identity — the same trust model as the extension (the bot never transmits
certificate bytes) and the same RBAC (`Key Vault Secrets User` on the machine's identity), just a
different fetcher. It converts to PEM in .NET rather than shelling out to `openssl.exe`, so nothing
depends on Apache's bundled OpenSSL build or its handling of legacy PKCS#12 encryption, and the PFX
never lands on disk.

The same rendered script serves both platforms — it detects at runtime which kind of machine it is
on (from the Connected Machine agent's `himds` service, rather than the `IDENTITY_ENDPOINT`
environment variable, which a long-running parent process may have started without) and picks the
matching identity endpoint:

| Machine | Endpoint | Handshake |
|---|---|---|
| Native Azure VM | `169.254.169.254/metadata/identity/oauth2/token` | Single request with `Metadata: true` |
| Azure Arc | `localhost:40342/metadata/identity/oauth2/token` (HIMDS) | First request returns 401 + `WWW-Authenticate: Basic realm=<file>`; the caller reads that file and echoes its contents back as the Basic credential |

Arc's extra step is deliberate on Microsoft's part: the challenge file is readable only by the local
Administrators group, so possessing its contents proves the caller is already privileged on the
machine rather than merely able to reach localhost. `runCommand` runs as SYSTEM, which qualifies.
The file's contents are the credential verbatim — not `base64(user:password)` — so they are sent
as-is rather than re-encoded.

Point your web server config at the Linux path once — it's a stable symlink the extension
maintains, so it never needs to change across renewals. IIS binding is handled for you when a site
name is configured.

## Troubleshooting

### Distribution Fails

**Symptoms:** Target shows "Failed" on Automation page

**Common causes:**

| Error | Cause | Solution |
|-------|-------|----------|
| `Permission denied` | Bot doesn't have RBAC on target | See the target's `access.md` under [Setup Guides](../../../Deployment/docs/setup/README.md) |
| `Resource not found` | Target resource doesn't exist | Verify resource name in Automation page |
| `Connection timeout` | Arc machine offline | Verify Arc machine is online (`az connectedmachine show`) |
| `Certificate not found` | Certificate deleted from Key Vault | Re-issue certificate |

### Certificate Not Appearing on Target

**For App Service:**
1. Verify hostname is bound to App Service
2. Verify certificate DNS names match hostname
3. Check Application Insights logs

**For Arc machines:**
1. Verify Arc machine is online
2. Verify machine's managed identity has Key Vault access
3. Check the Key Vault VM extension's own status/logs on the machine (Linux:
   `/var/log/azure/Microsoft.Azure.KeyVault.KeyVaultForLinux/*`; Windows: `Get-AzConnectedMachineExtension`)
4. Check the certificate actually landed where expected (Linux:
   `/var/lib/waagent/Microsoft.Azure.KeyVault.Store/`; Windows: `Cert:\LocalMachine\My`)

### Linux vs. Windows: certificate trust strictness

The two Key Vault VM extensions check certificate trust at different points in their lifecycle, so
the **same** certificate can distribute cleanly to a Windows target while permanently failing on a
Linux one — most commonly when the certificate came from a private/staging ACME CA whose root
certificate isn't in any OS's trust store (e.g. a commercial CA's staging endpoint, or any internal CA).

- **`KeyVaultForLinux`** validates the full certificate chain with OpenSSL *before* writing anything
  to `/var/lib/waagent/Microsoft.Azure.KeyVault.Store/`. If the chain doesn't verify up to a
  trusted root, it refuses to write the certificate at all and retries forever — the extension's
  `provisioningState` stays `Transitioning`/`Updating`, never reaching `Succeeded`, and its status
  message repeats something like `Chain validation failed with critical error: self-signed
  certificate in certificate chain (code: 19)`.
- **`KeyVaultForWindows` 3.x** just imports the certificate (and its chain) straight into the local
  certificate store (`Cert:\LocalMachine\My`, etc.) — Windows does not refuse the import based on
  chain trust. Trust is only evaluated later, at actual use (e.g. a TLS handshake), not at import
  time. **4.x** (see below) validates the chain of a TLS server certificate first and fails
  provisioning if it doesn't validate, like the Linux extension.

This is not a bug in either extension, or in this bot's issuance/merge logic — it's a genuine
difference in *when* each platform checks trust. Two ways to get a staging/private-CA certificate
onto a Linux target despite this:

1. **Switch to a CA with a publicly-trusted root** for anything targeting Linux (e.g. Let's Encrypt
   instead of a staging PKI endpoint) — the cleanest fix, since every machine already trusts it.
2. **Install the CA's root certificate into the target machine's own OS trust store**
   (`update-ca-certificates` on Ubuntu/Debian) — works, but is per-machine and needs repeating on
   every Linux target.

## API Reference

### Add Distribution Target

```http
POST /api/distribution/targets
Content-Type: application/json

{
  "certificateId": "autocert-example-com-cert",
  "targetType": "azure.app-service",
  "targetName": "myapp",
  "resourceGroup": "rg-app",
  "enabled": true
}
```

### Update Target

```http
PUT /api/distribution/targets/{targetId}
Content-Type: application/json

{
  "enabled": false
}
```

### Delete Target

```http
DELETE /api/distribution/targets/{targetId}
```

### Get Targets

```http
GET /api/distribution/targets?certificateId=<cert-id>
```

### Get Target Status

```http
GET /api/distribution/targets/{targetId}/status
```

Returns last distribution run status and timestamp.

### Redistribute Certificate

Manually trigger distribution to all targets:

```http
POST /api/certificates/{certificateId}/redistribute
```

## Performance & Limits

- **Max targets per certificate:** Unlimited
- **Max targets per subscription:** Limited by Azure ARM API quotas
- **Distribution timeout:** ~10 minutes per target
- **Retry logic:** Failed distributions retry automatically

## See Also

- [Setup Guides](../../../Deployment/docs/setup/README.md) — Per-target installation and RBAC setup
- [Features — Distribution](../../../Deployment/docs/features/distribution/README.md) — Technical deep dive
- [Troubleshooting](../../../Deployment/docs/troubleshooting/README.md) — Common issues
