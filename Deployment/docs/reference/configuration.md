# Configuration Reference

Complete reference for all application settings and environment variables.

## App Settings (AutoCert__*)

All settings are configured via Azure Function App application settings. Prefix: `AutoCert__`

### Certificate Renewal

| Setting | Default | Description |
|---------|---------|---|
| `RenewBeforeExpiry` | `30` | Days before expiry to renew (0-100) |

### ACME Account

ACME endpoint, contacts, and EAB are normally configured post-deployment via the
Settings page in the web UI (not at ARM deploy time) — see
[acme-client.md](../../../Development/docs/applications/acme-client.md#supported-certificate-authorities).

| Setting | Default | Description |
|---------|---------|---|
| `Endpoint` | *(none, required)* | ACME CA directory endpoint (shared by every configured ACME account) |
| `Contacts` | *(none, required)* | Email address for CA notices (without the `mailto:` prefix) |
| `AccountsJson` | *(none)* | JSON array of configured ACME accounts (EAB credential sets) — normally edited via the Settings page's "ACME accounts" list, not by hand. Most CAs only need one account; some require a separate account per certificate product — see [acme-client.md](../../../Development/docs/applications/acme-client.md#external-account-binding-eab-and-multiple-acme-accounts). |
| `ExternalAccountBinding__KeyId` | *(none)* | **Legacy.** EAB key identifier for the single-account case, required by some CAs (GlobalSign, Google Trust Services, SSL.com, ZeroSSL, DigiCert, etc.). Still read and auto-migrated into a `"legacy"`-id entry in `AccountsJson` the first time an ACME account is added/edited/removed via the Settings page. |
| `ExternalAccountBinding__HmacKey` | *(none)* | **Legacy.** EAB HMAC secret issued by the CA — see above. |
| `ExternalAccountBinding__Algorithm` | `HS256` | **Legacy.** EAB HMAC algorithm (`HS256`, `HS384`, or `HS512`) — see above. |
| `DefaultKeyType` | `RSA` | Key type (`RSA` or `EC`) pre-filled for a new certificate in the "Add Certificate" dialog |
| `DefaultKeySize` | `2048` | RSA key size (`2048`, `3072`, or `4096`) pre-filled when `DefaultKeyType` is `RSA` |
| `DefaultKeyCurveName` | `P-256` | EC curve (`P-256`, `P-384`, `P-521`, or `P-256K`) pre-filled when `DefaultKeyType` is `EC` |

### DNS Provider

Selected via the Settings page; each provider has its own `AutoCert__<ProviderKey>__*` fields (e.g. `AzureDns__SubscriptionId`, `Cloudflare__ApiToken`).

### Azure DNS (if using AzureDns provider)

| Setting | Default | Description |
|---------|---------|---|
| `AzureDns__SubscriptionId` | *(none)* | Subscription containing DNS zones |

### Entra ID Credential Rotation

| Setting | Default | Description |
|---------|---------|---|
| `EntraCredential__RotationEnabled` | `false` | Enable credential rotation |
| `EntraCredential__OldCredentialGracePeriodDays` | `7` | Days before revoking old credential |
| `EntraReader__TenantId` | *(none)* | Bot's Entra ID tenant |
| `EntraReader__ClientId` | *(none)* | Bot's app registration client ID |
| `EntraReader__ClientSecret` | *(none)* | Bot's app registration client secret |

### Webhooks & Notifications

| Setting | Default | Description |
|---------|---------|---|
| `Webhook__Endpoint` | *(none)* | Webhook URL (Slack, Teams, Generic) |
| `Webhook__Events` | *(none)* | Comma-separated events: Completed, Failed, UpdateAvailable |
| `Webhook__Secret` | *(none)* | HMAC secret for webhook validation |

### Durable Functions

| Setting | Default | Description |
|---------|---------|---|
| `DurableHistory__RetentionDays` | `30` | Days to keep orchestration history |

### Access Control

| Setting | Default | Description |
|---------|---------|---|
| `RequireAppRoles` | `false` | Enforce app role-based access control |

### Deployment & Updates

| Setting | Default | Description |
|---------|---------|---|
| `AutoCert__Release__GitHubRepository` | *(set by deployment)* | `owner/name` whose GitHub Releases the daily update check reads (`release.source` `github`) |
| `AutoCert__Release__StorageAccountName` / `AutoCert__Release__ContainerName` | *(set by deployment)* | Release storage account and container the daily update check reads (`release.source` `storage`) |
| `AutoCert__Release__Channel` | `stable` | Release channel this deployment tracks; `Update.ps1` keeps to it |

### Compliance and Reporting

| Setting | Default | Description |
|---------|---------|---|
| `ComplianceReporting__DataCollectionEndpoint` | *(none)* | Logs Ingestion API endpoint URI, set by `Deployment/infrastructure/bot/modules/compliance_reporting.bicep`'s Data Collection Endpoint output. Not user-configurable — see [Compliance and reporting](../features/compliance-reporting/README.md). |
| `ComplianceReporting__DataCollectionRuleId` | *(none)* | Immutable id of the Data Collection Rule compliance events are posted against. Same module's output. |
| `ComplianceReporting__StreamName` | *(none)* | Name of the DCR's custom stream (`Custom-AutoCertCompliance`). Same module's output. |

All three are absent on a deployment that hasn't redeployed since this feature shipped —
`ComplianceReportingService` treats that as "feature off" and silently no-ops rather than throwing.

---

## Environment Variables

These are typically not set directly, but some may be useful for local development:

| Variable | Purpose |
|---|---|
| `AZURE_SUBSCRIPTION_ID` | Default subscription for Azure CLI |
| `AZURE_TENANT_ID` | Default tenant for Entra ID |
| `AzureWebJobsStorage` | Storage account connection (managed by Function App) |
| `WEBSITE_INSTANCE_ID` | Function App instance ID (read-only) |

---

## Key Vault References

Secret values can be stored in Key Vault and referenced via syntax:

```
@Microsoft.KeyVault(SecretUri=https://vault-name.vault.azure.net/secrets/secret-name/)
```

Example:

```powershell
az functionapp config appsettings set `
  --resource-group <rg> `
  --name <app-name> `
  --settings @{
    "AutoCert__EntraReader__ClientSecret" = "@Microsoft.KeyVault(SecretUri=https://contoso-kv-autocert-sc-01-p.vault.azure.net/secrets/EntraReaderClientSecret/)"
  }
```

---

## Configuration Files (Deployment)

### Deployment settings files

The templates and your own files live in separate places:

```
Deployment/settings/
  templates/                     tracked templates — never edit these
    default.settings.example.json
    resources/vm.settings.example.json
    main.parameters.example.json
    ...
  default.settings.json          your working copies (git-ignored) — edit these
  resources/vm.settings.json
  main.parameters.json
  ...
```

Each template `templates/<path>/<name>.example.json` has a working copy `<path>/<name>.json` directly
under `settings/`. The working copy is what the scripts and the Bicep templates actually read.

- **First run.** `Deploy.ps1` copies every missing working copy from its template, lists the files
  it created and stops, so you can fill in your subscription, naming and resources before anything
  is deployed. `Update.ps1`, `Upgrade.ps1`, `Pre-install.ps1` and `Development/Release.ps1` /
  `Upload.ps1` do the same when they find a file missing.
- **Your values stay yours.** Real subscription ids, names and resource lists are never committed,
  and `git pull` never overwrites them.
- **New templates in a later version** are copied in the next time a script runs; a working copy
  that already exists is never touched. When a release adds a new setting, compare your copy with
  the template.
- **Before 1.2.0** these files were tracked directly and `main.parameters.json` lived next to
  `Deploy.ps1`. Back up any values you edited before pulling, then copy them into the new working
  copies. An existing `Deployment/main.parameters.json` is moved into `settings/` automatically.

### Deployment/settings/naming.settings.json

Your working copy of `templates/naming.settings.example.json`. Controls how every resource name is built:

```json
{
  "naming": {
    "customerPrefix": "contoso",
    "workload": "autocert",
    "shortWorkload": "aca",
    "regionCode": "sc",
    "instance": "01",
    "environment": "p",
    "separator": "-",
    "suffix": "",
    "uniqueSeed": "auto",
    "uniqueLength": 6
  },
  "abbreviations": { "functionApp": "func", "keyVault": "kv", "storageAccount": "st", "...": "..." },
  "resourceGroups": { "bot": "bot" },
  "appendUniqueTo": "storageAccount"
}
```

**See:** [Naming](naming.md) for the full reference.

### Deployment/settings/default.settings.json

The subscription to deploy to, the bot's own Key Vault and monitoring, DNS zones and other Key Vaults
it may use, hosting plan, sign-in and placement. The resources a distribution target type needs —
App Service sites, Front Door profiles, gateways, VMs, Arc machines and so on — are listed in their
own files under `resources/` instead (`resources/appservice.settings.json`, `resources/vm.settings.json`, …);
each target's `access.md` under [Setup guides](../setup/README.md) describes its file.
Release settings are in `release.settings.json` — see [Deployment & releases](../features/deployment-releases/README.md).

```json
{
  "subscriptionId": "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx",
  "dnsZones": [
    { "resourceGroup": "rg-dns", "name": "example.com" }
  ],
  "managedKeyVaults": [
    { "resourceGroup": "rg-shared", "name": "kv-team-a" }
  ],
  "keyVault": {
    "resourceGroup": "",
    "name": "",
    "subscriptionId": ""
  },
  "monitoring": {
    "createNew": true,
    "existingWorkspaceResourceId": ""
  },
  "bot": {
    "resourceGroup": "contoso-rg-bot-p",
    "functionAppName": "contoso-func-autocert-sc-01-p"
  },
  "hostingPlan": { "type": "FlexConsumption" },
  "placement": {
    "compute": { "resourceGroup": "", "subscriptionId": "", "createResourceGroup": null },
    "storage": { "resourceGroup": "", "subscriptionId": "", "createResourceGroup": null },
    "keyVault": { "resourceGroup": "", "subscriptionId": "", "createResourceGroup": null },
    "logAnalytics": { "resourceGroup": "", "subscriptionId": "", "createResourceGroup": null }
  }
}
```

`managedKeyVaults` lists additional, pre-existing Key Vaults the bot fully manages certificates in — beyond its own. It can issue new certificates directly into any of them (selectable in the web UI once more than one vault is configured), and renews/distributes from there via the daily renewal timer; no Event Grid subscription is created on these vaults. Each entry gets the same three roles the bot holds on its own vault (Key Vault Certificates Officer, Key Vault Secrets Officer, Key Vault Contributor), scoped to exactly that vault.

`keyVault` controls the bot's own vault. Leave `name` empty (the default) and this deployment creates a new vault named per `naming.settings.json` — redeploying is safe even if that vault already exists, since ARM just updates it in place, so there's no separate "does it exist yet" toggle to manage by hand. Only set `name` (+ `resourceGroup`, and `subscriptionId` if it's in a different subscription) to instead reference an EXISTING vault this deployment must NOT create or modify, e.g. one shared across multiple bots or owned by another team. Where a newly-created vault actually lands is a separate, rarely-touched question — see `placement` below.

`monitoring` controls the Log Analytics workspace behind Application Insights: `createNew: true` (the default) creates a new workspace; set it to `false` and fill in `existingWorkspaceResourceId` to attach to a shared/hub workspace instead — without adopting full [Enterprise mode](../setup/enterprise/README.md).

`placement` is **advanced and kept last on purpose** — leave it at its all-empty default unless a piece `Deployment/infrastructure/main.bicep` *creates* (compute, storage, Key Vault, or Log Analytics) must instead land in a resource group/subscription this deployment doesn't own, e.g. a platform team's pre-vended hub resource group in a hub-and-spoke topology. It is a different concept from `keyVault`/`monitoring.existingWorkspaceResourceId` above: those are for referencing a resource that already exists and must not be touched; `placement` only ever decides where a resource this deployment *creates* physically lands. The Azure region is always the single `location` deployment parameter, regardless of placement. Each component supports three shapes: leaving both `resourceGroup` and `subscriptionId` empty/`null` (the default, shown above, and the only choice most deployments ever need) reproduces today's single-resource-group behaviour exactly; setting `subscriptionId` alone keeps the same naming-standard resource group name but creates/references it in that not-owned subscription instead — pick a subscription, get the resource group and resource named per convention, no need to also spell out the resource group name; setting `resourceGroup` (optionally with `subscriptionId`) places it in an explicitly named not-owned resource group instead. `createResourceGroup: null` inherits the top-level `createResourceGroups` deployment parameter; set it to `true`/`false` per component when this deployment must not create the not-owned resource group itself (the platform team already vends it). Placement for Key Vault/Log Analytics only applies when this deployment actually creates that resource (`keyVault.createNew` / `monitoring.createNew` above) — a referenced *existing* vault or workspace already fully determines its own location via its own `resourceGroup`/`subscriptionId`.

---

## Local Development (host.json)

Function App host configuration for local development:

```json
{
  "version": "2.0",
  "logging": {
    "applicationInsights": {
      "samplingSettings": {
        "isEnabled": true,
        "samplingPercentage": 100
      }
    }
  },
  "extensions": {
    "durableTask": {
      "tracing": {
        "traceInputsAndOutputs": true
      }
    }
  }
}
```

**See:** `src/AutoCert.App/host.json`

---

## Examples

### Basic Setup (Cloudflare)

```powershell
az functionapp config appsettings set `
  --resource-group contoso-rg-bot-p `
  --name contoso-func-autocert-sc-01-p `
  --settings @{
    "AutoCert__DnsProvider" = "Cloudflare"
    "AutoCert__CloudFlare__ApiToken" = "your-api-token"
    "AutoCert__AcmeEndpoint" = "https://acme-v02.api.letsencrypt.org/directory"
    "AutoCert__ContactEmail" = "admin@example.com"
    "AutoCert__CertificateRenewal__RenewBeforeDays" = "30"
  }
```

### With Slack Notifications

```powershell
az functionapp config appsettings set `
  --resource-group contoso-rg-bot-p `
  --name contoso-func-autocert-sc-01-p `
  --settings @{
    "AutoCert__Webhook__Endpoint" = "https://hooks.slack.com/services/YOUR/WEBHOOK/URL"
    "AutoCert__Webhook__Events" = "Completed,Failed"
  }
```

### With Entra ID Credential Rotation

```powershell
az functionapp config appsettings set `
  --resource-group contoso-rg-bot-p `
  --name contoso-func-autocert-sc-01-p `
  --settings @{
    "AutoCert__EntraCredential__RotationEnabled" = "true"
    "AutoCert__EntraReader__TenantId" = "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx"
    "AutoCert__EntraReader__ClientId" = "yyyyyyyy-yyyy-yyyy-yyyy-yyyyyyyyyyyy"
    "AutoCert__EntraReader__ClientSecret" = "secret-value"
  }
```

---

## See Also

- [Setup Guides](../setup/README.md) — RBAC configuration for every distribution target
- [DNS Zones & Providers](../setup/dns-zones/README.md) — Provider-specific settings
- [Deployment & Setup](../getting-started/deployment-setup.md) — Deployment configuration
- [Azure Setup Guide](../getting-started/azure-setup.md) — Portal configuration
