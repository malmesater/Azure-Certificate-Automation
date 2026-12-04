# API Reference

Complete HTTP API endpoint reference for Azure Certificate Automation.

## Base URL

```
https://<function-app-name>.azurewebsites.net
```

All endpoints require Azure AD authentication (Bearer token from `az account get-access-token`).

## Authentication

Include bearer token in Authorization header:

```http
Authorization: Bearer eyJ0eXAiOiJKV1QiLCJhbGc...
```

## Error Responses

All error responses follow this format:

```json
{
  "error": "ErrorCode",
  "message": "Human-readable error message",
  "details": {
    "property": "Additional context"
  }
}
```

HTTP status codes:
- **200 OK** — Successful
- **202 Accepted** — Long-running operation accepted
- **400 Bad Request** — Invalid parameters
- **401 Unauthorized** — Missing/invalid token
- **403 Forbidden** — Insufficient permissions (role-based access)
- **404 Not Found** — Resource doesn't exist
- **500 Internal Server Error** — Server error

---

## Certificates Endpoints

### List Certificates

```http
GET /api/certificates
```

**Response:**
```json
[
  {
    "id": "autocert-example-com-cert",
    "dnsNames": ["example.com", "www.example.com"],
    "status": "Completed",
    "thumbprint": "abc123...",
    "issueDate": "2026-08-03T00:00:00Z",
    "expiryDate": "2027-08-03T00:00:00Z",
    "renewalDate": "2027-07-04T00:00:00Z"
  }
]
```

---

### Issue Certificate

```http
POST /api/certificates
Content-Type: application/json

{
  "dnsNames": ["example.com", "www.example.com", "*.api.example.com"]
}
```

**Response (202 Accepted):**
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

### Renew Certificate

```http
POST /api/certificates/{certificateId}/renew
```

Manually trigger renewal for a specific certificate.

**Response (202 Accepted):**
```json
{
  "status": "Processing",
  "message": "Renewal in progress"
}
```

**Access control:** Requires `AutoCert.CertificateContributor` app role (if enabled)

---

### Update Certificate Settings

```http
PUT /api/certificates/{certificateName}
Content-Type: application/json

{
  "dnsProviderName": "Cloudflare",
  "rotationEnabled": true
}
```

Edits an already-issued certificate's DNS provider (e.g. after moving DNS to a new provider), and
whether automatic rotation runs at all. No re-issuance happens — the next scheduled or manual
renewal picks up the new metadata. Setting
`rotationEnabled: false` pauses automatic ACME renewal only; the certificate stays valid and keeps
being distributed to its targets.

**Response (200 OK):** the updated certificate, same shape as `GET /api/certificates`.

**Access control:** Requires `AutoCert.CertificateContributor` app role (if enabled)

---

### Revoke Certificate

```http
DELETE /api/certificates/{certificateId}
```

Revoke certificate and remove from Key Vault.

**Response (200 OK):**
```json
{
  "status": "Success",
  "message": "Certificate revoked and removed"
}
```

**Access control:** Requires `AutoCert.CertificateContributor` app role (if enabled)

---

### Get Certificate Renewals

```http
GET /api/certificates/renewals
```

Get schedule for upcoming certificate renewals.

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

## Settings Endpoints

### Get Settings

```http
GET /api/settings
```

**Response:**
```json
{
  "dnsProvider": "AzureDns",
  "subscriptionId": "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx",
  "acmeEndpoint": "https://acme-v02.api.letsencrypt.org/directory",
  "contactEmail": "admin@example.com",
  "dnsZones": ["example.com"],
  "renewBeforeDays": 30
}
```

⚠️ **Note:** Secret fields (API keys) never returned to browser.

---

### Get Version

```http
GET /api/version
```

Any signed-in caller. The running version and, when the release source could be reached, the
newest published one. The newest version is looked up at most once an hour per instance.

**Response:**
```json
{
  "current": "1.2.1",
  "latest": "1.3.0",
  "updateAvailable": true,
  "releaseUrl": "https://github.com/malmesater/Azure-Certificate-Automation/releases/tag/v1.3.0"
}
```

`latest` is `null` when no release source is configured or it could not be reached; `releaseUrl`
is `null` for a release storage source.

---

### Update Settings

```http
PUT /api/settings
Content-Type: application/json

{
  "dnsProvider": "Cloudflare",
  "acmeEndpoint": "https://acme-v02.api.letsencrypt.org/directory",
  "contactEmail": "admin@example.com",
  "certificateKey": "cloudflare_api_token",
  "certificateValue": "new-api-token-value"
}
```

**Response (202 Accepted):**
```json
{
  "message": "Settings saved. Restart the app to apply the new configuration."
}
```

**Side effect:** None by itself — the change is written to Function App settings but doesn't take
effect until a restart. Add `"restartService": true` to the request body (with or without any
other fields) to restart immediately; this is what the "Restart service now" button in the web UI
sends. Without it, several settings changes can be saved in a row and applied with a single
restart (~30 seconds downtime) instead of one per change.

**Errors:** An invalid value (for example a service desk target id with characters Azure does not
allow in an app setting name) returns `400` with `{ "message": "…" }`. When Azure itself refuses the
write to the Function App's settings, the answer is `502` with the reason Azure gave, for example
`{ "message": "Azure rejected the change (HTTP 400): AppSetting with name '…' is not allowed." }`.
A `403` from Azure adds that the app's managed identity needs the Website Contributor role on the
Function App.

**Access control:** Requires `AutoCert.Admin` app role (if enabled)

---

### Send a Notification Test

```http
POST /api/notifications/test
Content-Type: application/json

{
  "channel": "serviceDesk",
  "id": "49c0452c715f46cdbf0549a587d83685"
}
```

`channel` is `webhook`, `serviceDesk` or `email`; `id` is the webhook target, service desk target or
e-mail recipient group (blank for `email` means every group). Sends one real test message through
that saved target.

**Response (200):**
```json
{ "ok": true, "message": "Ticket 4711 was created and closed again." }
```

A failing target also answers `200`, with `"ok": false` and what the other end said. The test uses
the configuration the app is running with, so a target saved but not yet restarted into reports that
it is not part of the running configuration.

**Access control:** Requires `AutoCert.Admin` app role (if enabled)

---

## Distribution Targets Endpoints

### List Targets

```http
GET /api/distribution/targets?certificateId=<cert-id>
```

**Query parameters:**
- `certificateId` — Filter by certificate (optional)

**Response:**
```json
[
  {
    "id": "target-123",
    "certificateId": "autocert-example-com-cert",
    "targetType": "azure.app-service",
    "targetName": "myapp",
    "resourceGroup": "rg-app",
    "owners": ["ops@example.com"],
    "enabled": true,
    "lastRunStatus": "Success",
    "lastRunDate": "2026-08-03T11:00:00Z"
  }
]
```

`owners` is an optional, free-text list of e-mail addresses for the people/team responsible for
this automation — purely informational, shown in the web UI's Automation
details drawer.

---

### Add Target

```http
POST /api/distribution/targets
Content-Type: application/json

{
  "certificateId": "autocert-example-com-cert",
  "targetType": "azure.app-service",
  "targetName": "myapp",
  "resourceGroup": "rg-app",
  "owners": ["ops@example.com"],
  "enabled": true
}
```

**Supported target types:**
- `azure.app-service` — Azure App Service (requires `targetName` field)
- `azure.front-door` — Azure Front Door / CDN (requires `targetName`, `endpointName`, `routeName` fields)
- `azure.application-gateway` — Azure Application Gateway (requires `targetName` and `parameters.sslCertificateName` field; optional `parameters.certificateSource` — `"keyVaultReference"` (default) or `"pfx"`, see [Application Gateways setup guide](../setup/application-gateways/README.md))
- `azure.api-management` — Azure API Management (requires `targetName` and `parameters.hostName` field; optional `parameters.hostnameType` — `"Proxy"` (default), `"Portal"`, `"Management"`, `"Scm"`, `"DeveloperPortal"`, or `"ConfigurationApi"`; optional `parameters.certificateSource` — `"keyVaultReference"` (default) or `"pfx"`; optional `parameters.identityClientId`, `parameters.defaultSslBinding`, `parameters.negotiateClientCertificate` — see [API Management setup guide](../setup/api-management/README.md))
- `azure.container-apps` — Azure Container Apps (requires `targetName` (the Container App) and `parameters.environmentName` (the Managed Environment) fields; optional `parameters.environmentResourceGroup` when the environment lives in a different resource group than the app; optional `parameters.certificateSource` — `"keyVaultReference"` (default) or `"pfx"`; optional `parameters.identity` — a user-assigned managed identity resource ID, or omit for the environment's system-assigned identity — see [Container Apps setup guide](../setup/container-apps/README.md))
- `azure.aks` — Azure Kubernetes Service (requires `targetName` (the AKS cluster), `parameters.namespace`, `parameters.secretProviderClassName`, `parameters.secretName`, and `parameters.identityClientId` (an Azure Workload Identity's client ID — required, no system-assigned fallback) fields; manages a `SecretProviderClass` custom resource via the Kubernetes API, not ARM — see [AKS setup guide](../setup/aks/README.md))
- `arc.linux.nginx` — Azure Arc Linux + Nginx (requires `targetName` field)
- `arc.linux.apache2` — Azure Arc Linux + Apache2 (requires `targetName` field)
- `arc.windows.iis` — Azure Arc Windows + IIS (requires `targetName` and `parameters.iisWebSiteName` field)

**Example: Application Gateway target (Key Vault reference, default):**
```json
{
  "certificateId": "autocert-example-com-cert",
  "targetType": "azure.application-gateway",
  "targetName": "my-gateway",
  "resourceGroup": "rg-network",
  "parameters": {
    "sslCertificateName": "my-ssl-cert"
  },
  "enabled": true
}
```

**Example: Application Gateway target (direct PFX upload, no gateway-side managed identity needed):**
```json
{
  "certificateId": "autocert-example-com-cert",
  "targetType": "azure.application-gateway",
  "targetName": "my-gateway",
  "resourceGroup": "rg-network",
  "parameters": {
    "sslCertificateName": "my-ssl-cert",
    "certificateSource": "pfx"
  },
  "enabled": true
}
```

**Example: API Management target (Key Vault reference, default):**
```json
{
  "certificateId": "autocert-example-com-cert",
  "targetType": "azure.api-management",
  "targetName": "my-apim",
  "resourceGroup": "rg-apis",
  "parameters": {
    "hostName": "api.contoso.com"
  },
  "enabled": true
}
```

**Example: API Management target (direct PFX upload, no service-side managed identity needed):**
```json
{
  "certificateId": "autocert-example-com-cert",
  "targetType": "azure.api-management",
  "targetName": "my-apim",
  "resourceGroup": "rg-apis",
  "parameters": {
    "hostName": "api.contoso.com",
    "certificateSource": "pfx"
  },
  "enabled": true
}
```

**Example: Container Apps target (Key Vault reference, default):**
```json
{
  "certificateId": "autocert-example-com-cert",
  "targetType": "azure.container-apps",
  "targetName": "my-app",
  "resourceGroup": "rg-apps",
  "parameters": {
    "environmentName": "my-environment"
  },
  "enabled": true
}
```

**Example: Container Apps target (direct PFX upload, no environment-side managed identity needed):**
```json
{
  "certificateId": "autocert-example-com-cert",
  "targetType": "azure.container-apps",
  "targetName": "my-app",
  "resourceGroup": "rg-apps",
  "parameters": {
    "environmentName": "my-environment",
    "certificateSource": "pfx"
  },
  "enabled": true
}
```

**Example: AKS target:**
```json
{
  "certificateId": "autocert-example-com-cert",
  "targetType": "azure.aks",
  "targetName": "my-cluster",
  "resourceGroup": "rg-aks",
  "parameters": {
    "namespace": "web",
    "secretProviderClassName": "example-com-spc",
    "secretName": "example-com-tls",
    "identityClientId": "11111111-1111-1111-1111-111111111111"
  },
  "enabled": true
}
```

**Response:**
```json
{
  "id": "target-123",
  "certificateId": "autocert-example-com-cert",
  "targetType": "azure.app-service",
  "targetName": "myapp",
  "resourceGroup": "rg-app",
  "enabled": true
}
```

**Access control:** Requires `AutoCert.DistributionContributor` app role (if enabled)

---

### Update Target

```http
PUT /api/distribution/targets/{targetId}
Content-Type: application/json

{
  "enabled": false
}
```

**Response:**
```json
{
  "id": "target-123",
  "enabled": false
}
```

An edit that changes what is pushed where — the resource, any parameter such as `services`, or
switching the automation back on — also starts a push straight away (for every enabled automation
on that certificate), provided the certificate already exists. Changing only owners, tags or scope
does not.

---

### Delete Target

```http
DELETE /api/distribution/targets/{targetId}
```

**Response:**
```json
{
  "status": "Success",
  "message": "Target deleted"
}
```

---

### Redistribute Certificate

```http
POST /api/distribution/targets/{targetId}/redistribute
```

Manually trigger distribution to a specific target.

**Response (202 Accepted):**
```json
{
  "status": "Processing",
  "message": "Distribution in progress"
}
```

---

## Entra ID Endpoints

### List App Registrations

```http
GET /api/app-registrations
```

**Response:**
```json
[
  {
    "id": "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx",
    "displayName": "My API",
    "appId": "yyyyyyyy-yyyy-yyyy-yyyy-yyyyyyyyyyyy",
    "appType": "Application",
    "createdAt": "2026-01-01T00:00:00Z",
    "ownedByBot": true,
    "owners": [
      { "id": "zzzzzzzz-zzzz-zzzz-zzzz-zzzzzzzzzzzz", "displayName": "Jane Doe", "mail": "jane@example.com" }
    ]
  }
]
```

`owners` is read-only, sourced from the object's `owners` in Entra ID
itself via Microsoft Graph — not editable through this API. It's a separate concept from
`ownedByBot`, which only reflects whether the bot's own identity is one of these owners.

---

### List Enterprise Applications

```http
GET /api/enterprise-applications
```

Same response format as App Registrations.

---

### List App Proxy Applications

```http
GET /api/app-proxy-applications
```

Same response format as App Registrations, filtered to Application Proxy apps.

---

### Add Entra Credential

```http
POST /api/entra/credentials
Content-Type: application/json

{
  "objectId": "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx",
  "appId": "yyyyyyyy-yyyy-yyyy-yyyy-yyyyyyyyyyyy",
  "displayName": "My App",
  "kind": "AppRegistration",
  "isSubTenant": false,
  "credentialType": "Secret",
  "certificateName": "autocert-example-com-cert",
  "rotateWithinDays": 30,
  "credentialLifetimeDays": 180,
  "enabled": true
}
```

**Fields:**
- `objectId` — Entra ID app/service principal object ID (required)
- `appId` — Client ID (`appId`) shared between an application and its service principal (required)
- `displayName` — Optional display name, captured for the UI without another Graph round-trip
- `kind` — `AppRegistration` or `EnterpriseApplication` (required)
- `isSubTenant` — Whether the object lives in the configured sub-tenant rather than the bot's own home tenant (default: false)
- `credentialType` — `Secret`, `Certificate`, or `AppProxyCertificate` (required)
- `certificateName` — Key Vault certificate to attach; required when `credentialType` is `Certificate`/`AppProxyCertificate`, ignored otherwise
- `rotateWithinDays` — Rotate the credential once it's within this many days of expiring (default: 30)
- `credentialLifetimeDays` — How long each newly-generated **secret** is valid for, in days. Must be one of `90`, `180`, `365`, `545`, `730` (default: `180`). Only meaningful when `credentialType` is `Secret` — certificate-based types always inherit their expiry from the attached Key Vault certificate.
- `enabled` — Registrations are enabled by default; disabled ones stay listed but are skipped by the automated daily rotation sweep (manual "Rotate now" still works) — this is the "auto rotation" toggle.

**Response:**
```json
{
  "id": "a1b2c3d4e5f6",
  "objectId": "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx",
  "appId": "yyyyyyyy-yyyy-yyyy-yyyy-yyyyyyyyyyyy",
  "displayName": "My App",
  "kind": "AppRegistration",
  "credentialType": "Secret",
  "rotateWithinDays": 30,
  "credentialLifetimeDays": 180,
  "enabled": true,
  "createdAtUtc": "2026-08-06T00:00:00Z",
  "updatedAtUtc": "2026-08-06T00:00:00Z"
}
```

**Access control:** Requires `AutoCert.EntraIDContributor` app role (if enabled)

---

### Get Entra Credentials


```http
GET /api/entra/credentials?applicationId=<app-id>
```

---

### Rotate Entra Credential

```http
POST /api/entra/credentials/{applicationId}/{credentialId}/rotate
```

Manually trigger credential rotation.

**Response (202 Accepted):**
```json
{
  "status": "Processing",
  "message": "Rotation in progress"
}
```

---

### Delete Entra Credential

```http
DELETE /api/entra/credentials/{applicationId}/{credentialId}
```

Stop automatic rotation for this credential.

---

## Operations Endpoints

### Get Operation Status

```http
GET /api/operations/{operationId}
```

Track long-running operations (certificate issuance, distribution, rotation).

**Response:**
```json
{
  "id": "operation-123",
  "type": "CertificateIssuance",
  "status": "Running",
  "progress": 45,
  "startedAt": "2026-08-03T12:00:00Z",
  "completedAt": null,
  "result": null,
  "error": null
}
```

**Status values:**
- `Running` — Operation in progress
- `Completed` — Operation succeeded
- `Failed` — Operation failed

---

## DNS Zones Endpoint

### List DNS Zones

```http
GET /api/dns-zones
```

Get list of Azure DNS zones the bot has access to.

**Response:**
```json
[
  {
    "name": "example.com",
    "resourceGroup": "rg-dns",
    "subscriptionId": "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx"
  }
]
```

---

## Vaults Endpoint

### List Vaults

```http
GET /api/vaults
```

Every Key Vault this bot fully manages certificates in — its own home vault first, then each
entry from `Deployment/settings/default.settings.json`'s `managedKeyVaults`. Most deployments only
ever have one. Used by the web UI's vault selector.

**Response:**
```json
["contoso-kv-autocert-sc-01-p", "kv-team-a"]
```

---

## Examples

### Issue Certificate and Wait for Completion

```powershell
# Issue certificate
$response = Invoke-WebRequest -Method POST `
  -Uri "https://mybot.azurewebsites.net/api/certificates" `
  -Headers @{ Authorization = "Bearer $token" } `
  -Body '{"dnsNames":["example.com","www.example.com"]}' `
  -ContentType "application/json"

$cert = $response.Content | ConvertFrom-Json
$operationId = $cert.id

# Poll for completion
do {
  $status = Invoke-WebRequest -Method GET `
    -Uri "https://mybot.azurewebsites.net/api/operations/$operationId" `
    -Headers @{ Authorization = "Bearer $token" } | 
    Select-Object -ExpandProperty Content | ConvertFrom-Json
  
  if ($status.status -eq "Completed") {
    Write-Host "Certificate issued: $($status.result)"
    break
  }
  
  Start-Sleep -Seconds 5
} while ($status.status -eq "Running")
```

---

## Rate Limiting

No explicit rate limiting, but:
- ACME CA (Let's Encrypt) has rate limits (see their docs)
- Azure APIs have subscription-level quotas
- Respect backoff intervals for polling

---

## See Also

- [Functions Reference](../../../Development/docs/functions/README.md) — Detailed function documentation (internal)
- [Troubleshooting](../troubleshooting/README.md) — Common API errors
