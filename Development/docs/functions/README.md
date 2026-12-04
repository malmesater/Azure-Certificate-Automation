# Functions Reference

Complete reference for all timer functions (scheduled tasks) and HTTP functions (API endpoints).

## 📋 Table of Contents

1. [Timer Functions](#timer-functions) — Scheduled background tasks
2. [HTTP Functions](#http-functions) — API endpoints
3. [Function Configuration](#function-configuration)
4. [Monitoring & Troubleshooting](#monitoring--troubleshooting)
5. [Durable and Event Grid Functions](#durable-and-event-grid-functions) — where the rest are documented

---

## Timer Functions

Scheduled tasks that run automatically on a timer.

### Certificate Renewal Scheduler

**Function:** [`RenewCertificates.cs`](../../src/AutoCert.App/Functions/Timer/RenewCertificates.cs)  
**Schedule:** Daily at 00:00 UTC (`0 0 0 * * *`)  
**Timeout:** ~30 minutes  

**What it does:**
1. Queries all certificates in Key Vault
2. Checks which ones are approaching expiry
3. For each certificate within renewal window:
   - Triggers `CertificateRenewalSchedulerOrchestrator`
   - Waits until renewal time
   - Issues new certificate (same as manual issuance)
   - Triggers distribution to all registered targets
   - Sends notification

**Configuration:**
```json
{
  "AutoCert__CertificateRenewal__RenewBeforeDays": 30,
  "AutoCert__CertificateRenewal__Enabled": true
}
```

**Status in Portal:**
- Application Insights → Traces → Filter by function name
- Function App → Functions → RenewCertificates → Monitor

**Troubleshooting:**
- Not running? Check function is enabled (`AutoCert__CertificateRenewal__Enabled`)
- Check timer trigger settings in `host.json`
- Verify App Insights shows recent runs

---

### Entra ID Credential Rotation

**Function:** [`RotateEntraCredentials.cs`](../../src/AutoCert.App/Functions/Timer/RotateEntraCredentials.cs)  
**Schedule:** Daily at 02:00 UTC (`0 0 2 * * *`)  
**Timeout:** ~30 minutes  

**What it does:**
1. Queries Entra ID for registered applications owned by bot
2. Checks which ones have scheduled credential rotations
3. For each application:
   - Generates new client secret or certificate credential
   - Stores in Key Vault
   - Updates Entra ID app
   - Revokes old credential (configurable delay)
   - Sends notification

**Configuration:**
```json
{
  "AutoCert__EntraCredential__RotationEnabled": true,
  "AutoCert__EntraCredential__OldCredentialGracePeriodDays": 7
}
```

**Prerequisites:**
- Entra ID app registration created with `Application.ReadWrite.OwnedBy` permission
- See [`applications/entra-credential-rotation.md`](../applications/entra-credential-rotation.md) and [`setup/entra-id/`](../../../Deployment/docs/setup/entra-id/README.md)

---

### Sync Entra Directory

**Function:** [`SyncEntraDirectory.cs`](../../src/AutoCert.App/Functions/Timer/SyncEntraDirectory.cs)  
**Schedule:** Every 4 hours — 00:00, 04:00, 08:00, 12:00, 16:00, 20:00 UTC (`0 0 */4 * * *`)  
**Timeout:** ~15 minutes  

**What it does:**
1. Queries Microsoft Graph for all applications in tenant
2. Takes snapshot of current apps
3. Stores in `entraDirectorySnapshot` table
4. Used by credential rotation function to discover new apps

**Configuration:**
```json
{
  "AutoCert__EntraSync__Enabled": true
}
```

---

### Update Checker

**Function:** [`CheckForUpdates.cs`](../../src/AutoCert.App/Functions/Timer/CheckForUpdates.cs)  
**Schedule:** Daily at 06:00 UTC (`0 6 0 * * *`)  
**Timeout:** ~5 minutes  

**What it does:**
1. Reads the latest version from the configured release source — the GitHub Releases API, or the release storage account's `autocert-latest.zip` metadata
2. Compares to current deployed version
3. If newer version available:
   - Sends an `UpdateAvailable` notification through every configured channel (webhook, e-mail, service desk) with both versions

**Configuration:**
```json
{
  "AutoCert__Webhook__Events": ["UpdateAvailable"],
  "AutoCert__Webhook__Endpoint": "https://hooks.slack.com/..."
}
```

**Note:** Only sends notification if webhook endpoint and event type are configured.

---

### Purge Instance History

**Function:** [`PurgeInstanceHistory.cs`](../../src/AutoCert.App/Functions/Timer/PurgeInstanceHistory.cs)  
**Schedule:** Daily at 03:00 UTC (`0 3 0 * * *`)  
**Timeout:** ~10 minutes  

**What it does:**
1. Queries Durable Functions history tables
2. Deletes orchestration instances older than retention period
3. Frees up storage space

**Configuration:**
```json
{
  "AutoCert__DurableHistory__RetentionDays": 30
}
```

---

## HTTP Functions

API endpoints that respond to HTTP requests.

### Certificate Management

#### Issue Certificate

```http
POST /api/certificates
Content-Type: application/json
Authorization: Bearer <token>

{
  "dnsNames": ["example.com", "www.example.com", "*.api.example.com"]
}
```

**Response:**
```json
{
  "id": "autocert-example-com-cert",
  "dnsNames": ["example.com", "www.example.com", "*.api.example.com"],
  "status": "Processing",
  "createdAt": "2026-08-03T12:00:00Z"
}
```

**Access control:** Requires `AutoCert.CertificateContributor` app role (if enabled)

---

#### Get Certificates

```http
GET /api/certificates
Authorization: Bearer <token>
```

**Response:**
```json
[
  {
    "id": "autocert-example-com-cert",
    "dnsNames": ["example.com", "www.example.com"],
    "status": "Completed",
    "issueDate": "2026-08-03T00:00:00Z",
    "expiryDate": "2027-08-03T00:00:00Z",
    "thumbprint": "abc123..."
  }
]
```

---

#### Renew Certificate

```http
POST /api/certificates/{certificateId}/renew
Authorization: Bearer <token>
```

Manually trigger renewal for a specific certificate (normally automatic).

---

#### Revoke Certificate

```http
DELETE /api/certificates/{certificateId}
Authorization: Bearer <token>
```

Revoke a certificate and remove from Key Vault.

**Access control:** Requires `AutoCert.CertificateContributor` app role (if enabled)

---

#### Get Certificate Renewals

```http
GET /api/certificates/renewals
Authorization: Bearer <token>
```

**Response:**
```json
{
  "nextRenewal": "2027-07-04T00:00:00Z",
  "renewals": [
    {
      "certificateId": "autocert-example-com-cert",
      "expiryDate": "2027-08-03T00:00:00Z",
      "renewalDate": "2027-07-04T00:00:00Z"
    }
  ]
}
```

---

### Settings

#### Get Settings

```http
GET /api/settings
Authorization: Bearer <token>
```

**Response:**
```json
{
  "dnsProvider": "CloudFlare",
  "acmeEndpoint": "https://acme-v02.api.letsencrypt.org/directory",
  "contactEmail": "admin@example.com",
  "dnsZones": ["example.com"]
}
```

⚠️ **Note:** Secret fields (API keys) never returned to browser.

---

#### Update Settings

```http
PUT /api/settings
Content-Type: application/json
Authorization: Bearer <token>

{
  "dnsProvider": "AzureDns",
  "subscriptionId": "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx",
  "acmeEndpoint": "https://acme-v02.api.letsencrypt.org/directory",
  "contactEmail": "admin@example.com",
  "certificateKey": "cloudflare-api-token",
  "certificateValue": "new-api-token"
}
```

**Access control:** Requires `AutoCert.Admin` app role (if enabled)

**Effect:** Saved but not applied until restarted — add `"restartService": true` to the request
body to restart immediately, or save several changes first and restart once at the end. See
[api-reference.md](../../../Deployment/docs/reference/api-reference.md#update-settings).

---

### Distribution Targets

#### Add Target

```http
POST /api/distribution/targets
Content-Type: application/json
Authorization: Bearer <token>

{
  "certificateId": "autocert-example-com-cert",
  "targetType": "azure.app-service",
  "targetName": "myapp",
  "resourceGroup": "rg-app",
  "enabled": true
}
```

**Access control:** Requires `AutoCert.DistributionContributor` app role (if enabled)

---

#### Get Targets

```http
GET /api/distribution/targets?certificateId=<cert-id>
Authorization: Bearer <token>
```

---

#### Update Target

```http
PUT /api/distribution/targets/{targetId}
Content-Type: application/json
Authorization: Bearer <token>

{
  "enabled": false
}
```

An edit that changes the resource, a parameter (such as `services`) or re-enables the target starts
a `CertificateDistributionOrchestrator.DistributeCertificate` run, if the certificate exists and
`DistributionAutoStartService` allows it. Owner, tag and scope edits do not.

---

#### Delete Target

```http
DELETE /api/distribution/targets/{targetId}
Authorization: Bearer <token>
```

---

### Entra ID / App Registrations

#### Get App Registrations

```http
GET /api/app-registrations
Authorization: Bearer <token>
```

**Response:**
```json
[
  {
    "id": "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx",
    "displayName": "My API",
    "appId": "yyyyyyyy-yyyy-yyyy-yyyy-yyyyyyyyyyyy",
    "createdAt": "2026-01-01T00:00:00Z"
  }
]
```

---

#### Get Enterprise Applications

```http
GET /api/enterprise-applications
Authorization: Bearer <token>
```

Similar response as App Registrations, filtered to Enterprise Applications.

---

#### Get App Proxy Applications

```http
GET /api/app-proxy-applications
Authorization: Bearer <token>
```

Applications published via Microsoft Entra Application Proxy.

---

#### Add Entra Credential Target

```http
POST /api/entra/credentials
Content-Type: application/json
Authorization: Bearer <token>

{
  "applicationId": "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx",
  "credentialType": "ClientSecret",
  "rotationEnabled": true
}
```

---

#### Rotate Entra Credential (Manual)

```http
POST /api/entra/credentials/{applicationId}/{credentialId}/rotate
Authorization: Bearer <token>
```

Manually trigger credential rotation (normally automatic via timer).

---

### Operations

#### Get Operation Status

```http
GET /api/operations/{operationId}
Authorization: Bearer <token>
```

**Response:**
```json
{
  "id": "operation-id",
  "type": "CertificateIssuance",
  "status": "Running",
  "progress": 45,
  "startedAt": "2026-08-03T12:00:00Z"
}
```

---

## Function Configuration

### Environment Variables

All configuration is via app settings (can be edited in Azure Portal or via CLI):

```powershell
# View all settings
az functionapp config appsettings list --resource-group <rg> --name <app-name>

# Set a setting
az functionapp config appsettings set --resource-group <rg> --name <app-name> --settings KEY=VALUE
```

### Common Settings

| Setting | Example | Purpose |
|---------|---------|---------|
| `AutoCert__CertificateRenewal__RenewBeforeDays` | `30` | Days before expiry to renew |
| `AutoCert__CertificateRenewal__Enabled` | `true` | Enable/disable renewal scheduler |
| `AutoCert__DnsProvider` | `CloudFlare` | Current DNS provider |
| `AutoCert__Webhook__Endpoint` | `https://hooks.slack.com/...` | Webhook URL for notifications |
| `AutoCert__Webhook__Events` | `Completed,Failed,UpdateAvailable` | Comma-separated events to notify |
| `AutoCert__RequireAppRoles` | `true` | Enforce app role-based access |

See [`reference/configuration.md`](../../../Deployment/docs/reference/configuration.md) for complete list.

---

## Monitoring & Troubleshooting

### View Function Logs

**In Azure Portal:**
1. Function App → Functions → [Function name] → Monitor
2. Shows recent runs and execution times

**Via Application Insights:**
```powershell
# Query recent function runs
az monitor app-insights query --app <app-id> --analytics-query "
traces
| where tostring(customDimensions.functionName) == 'RenewCertificates'
| project timestamp, message, severityLevel
| order by timestamp desc
| limit 100
"
```

### Function Not Triggering

**Causes:**
- Timer function disabled in settings
- Function App stopped
- Host.json misconfigured
- Storage account connection issue

**Solutions:**
1. Check function is enabled: `az functionapp config appsettings show`
2. Check Function App is started: `az functionapp start --resource-group <rg> --name <app-name>`
3. Check Application Insights logs
4. Verify storage account is accessible

### Long-Running Operations

Some operations (certificate issuance, distribution) use Durable Functions orchestrations. Track progress:

```http
GET /api/operations/{operationId}
```

Or check Application Insights for orchestration logs.
---

## Durable and Event Grid Functions

This page covers the two kinds of function you invoke directly. The rest of the app's functions are
never called by hand:

| Kind | Functions | Documented in |
| --- | --- | --- |
| Durable orchestrators + activities | `CertificateIssuanceOrchestrator`, `CertificateRenewalSchedulerOrchestrator`, `CertificateDistributionOrchestrator`, `EntraCredentialRotationOrchestrator`, and the `*Activities` classes they call | [Certificate lifecycle](../../../Deployment/docs/features/certificate-lifecycle/README.md), [Distribution](../../../Deployment/docs/features/distribution/README.md), [Entra credential rotation](../../../Deployment/docs/features/entra-credential-rotation/README.md) |
| Event Grid / queue | `KeyVaultSecretNewVersionEventHandler`, `KeyVaultSecretNewVersionQueueHandler` — react to a new Key Vault certificate version by kicking off distribution | [Distribution](../../../Deployment/docs/features/distribution/README.md) |

---

## See Also

- [Applications Reference](../applications/README.md) — All applications and components
- [API Reference](../../../Deployment/docs/reference/api-reference.md) — Complete API documentation
- [Configuration Reference](../../../Deployment/docs/reference/configuration.md) — All settings
- [Troubleshooting](../../../Deployment/docs/troubleshooting/README.md) — Common issues
