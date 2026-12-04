# FAQ — Frequently Asked Questions

## General Questions

### What is Azure Certificate Automation?

It's a system that automatically:
1. **Issues & renews** TLS certificates (via Let's Encrypt or any ACME CA) using DNS validation
2. **Stores** certificates in Azure Key Vault
3. **Distributes** certificates to your Azure resources and Arc machines
4. **Rotates** Entra ID (Azure AD) application credentials

All fully automated, no manual intervention needed.

### How much does it cost?

The bot itself is free (open source). You pay for:
- **Azure Function App** (~$10-30/month depending on consumption)
- **Azure Key Vault** (~$1/month for the vault, plus per-operation costs)
- **Azure Storage** (negligible)
- **Application Insights** (free tier available, ~$5-30/month for production)
- **Azure DNS zones** (if using Azure DNS, ~$0.50/month per zone)

Total: **~$15-65/month** for a typical small-to-medium deployment.

### Is it secure?

Yes:
- Uses system-assigned managed identities (no keys in code)
- RBAC for all Azure resources
- Certificates encrypted in Key Vault
- No secrets stored locally
- Uses HTTPS everywhere
- Open source — code can be audited

### Can I use it for multiple domains?

Yes:
- Issue certificates for multiple domains in one order (e.g., `example.com`, `*.example.com`, `api.example.com`)
- Distribute to multiple App Services, Front Door profiles, Arc machines
- Rotate credentials for multiple Entra ID apps

### Can I use it for multiple subscriptions?

Yes:
- Bot runs in one subscription
- Can manage resources in other subscriptions (DNS zones, App Services, Arc machines)
- Configure via `Deployment/settings/default.settings.json`

---

## Deployment & Setup

### How long does deployment take?

**Quick deployment (recommended):** ~5-10 minutes  
**Manual deployment:** ~30-45 minutes  

Deployment includes:
- Creating resource group
- Deploying Function App, Key Vault, Storage
- Deploying database tables for registries
- Granting RBAC roles
- Pulling and deploying pre-built release

### Do I need .NET SDK and Node.js to deploy?

**No** for quick deployment (just Azure CLI).

**Yes** only if:
- You want to build from source (`-BuildFromSource` flag)
- You're modifying the code
- You're cutting releases

### Can I deploy to an existing resource group?

Yes:
1. Use `Deployment/infrastructure/bot/azuredeploy.bicep` directly (resource-group scoped)
2. Or create resource group first, then run `Deploy.ps1`

### How do I update an existing deployment?

```powershell
# App update (quick, no infrastructure changes)
.\Deployment\Update.ps1 -Version 1.0.0

# Infrastructure upgrade
.\Deployment\Upgrade.ps1  # Snapshots current config
.\Deployment\Deploy.ps1   # Applies new infrastructure
```

### Can I use a different Azure DNS provider?

Yes! Supported providers:
- **Azure DNS** (recommended if in Azure)
- **Cloudflare** (if domains there)
- **Route 53** (if on AWS)
- **GoDaddy**, **OVH**, **Gandi**, etc. (15+ total)

Configure on Setup page in web UI.

---

## Certificates & ACME

### What ACME CAs are supported?

Any ACME v2-compatible CA:
- **Let's Encrypt** (default, free)
- **BuyPass Go** (free, different rate limits)
- **ZeroSSL** (free, up to 3 certs)
- **Any custom ACME v2 CA**

Default endpoint is Let's Encrypt production. Change via Settings page.

### How often are certificates renewed?

**Default:** 30 days before expiry  
**Configurable:** Via `AutoCert__CertificateRenewal__RenewBeforeDays`

So a 90-day Let's Encrypt cert would renew at day 60.

### What happens if renewal fails?

1. Bot retries automatically (daily for 30 days)
2. Sends webhook notification (Slack/Teams/etc.)
3. Certificate continues to work until expiry
4. You get notified to investigate

Check logs in Application Insights or try manual renewal on Certificates page.

### Can I issue wildcard certificates?

Yes:
- `*.example.com` — covers all subdomains
- Cannot bind to a single hostname (must point to all vhosts using it)
- Can issue both `*.example.com` and `example.com` in one cert

### Can I issue certificates for domains not in my DNS provider?

No:
- Bot needs to create DNS TXT record (`_acme-challenge`) to prove ownership
- Only works with DNS providers the bot supports
- Private DNS doesn't work (ACME CA can't validate)

### Can I revoke certificates?

Yes:
- Certificates page → Select cert → **Revoke**
- Tells ACME CA to revoke the cert
- Removes from Key Vault
- Doesn't remove from servers (you must do that via distribution)

### What if I lose access to a domain?

1. Bot can't renew it automatically (DNS validation fails)
2. Certificate expires after grace period (~60-90 days)
3. Remove from distribution targets before expiry
4. Issue new certificate for remaining domains (if multi-domain cert)

---

## Distribution & Targets

### Which platforms can receive certificates?

- **Azure App Service** — native Key Vault integration
- **Azure Front Door / CDN** — via secrets
- **Azure Arc Linux (Nginx/Apache2)** — push via runCommand
- **Azure Arc Windows (IIS)** — push via runCommand

### Can I auto-bind custom domains?

Partially:
- **App Service & Front Door:** Auto-bind subdomains (e.g., `www.example.com` if cert has `*.example.com`)
- **Arc machines:** Manual vhost configuration required
- **Apex domains (e.g., `example.com`):** Manual bind required (no Azure DNS Alias support yet)

### What if distribution fails?

1. Bot retries automatically
2. Status shows "Failed" on Automation page
3. Check Application Insights logs
4. Common causes: missing RBAC, resource doesn't exist, offline Arc machine
5. Fix issue and click **Redistribute** button

### Can I distribute one certificate to multiple targets?

Yes:
- Certificates page → Select cert
- Add multiple targets (App Service, Front Door, Arc machines)
- All receive certificate on next renewal

### Can I remove a target without removing the certificate?

Yes:
- Automation page → Select target → **Delete**
- Certificate remains in Key Vault
- Won't be pushed to that target anymore
- Other targets still get it

---

## Entra ID Credential Rotation

### What can be rotated?

- **Client secrets** (passwords) on Entra ID apps
- **Certificate credentials** (PFX certs) on Entra ID apps

Both are stored in Key Vault after rotation.

### How is rotation different from certificate issuance?

- **Certificate issuance:** Creates TLS certificates for domains (web servers)
- **Credential rotation:** Rotates secrets/certs used by apps to authenticate to other services

Example: An API app needs a secret to call Microsoft Graph — rotation manages that secret.

### Which apps can be rotated?

- **App Registrations** you own
- **Enterprise Applications** (Service Principals) you own

The bot shows "Owned by bot" flag on apps it can rotate. Only the bot can change credentials on apps it owns.

### How often are credentials rotated?

**Default:** Daily (configurable via Settings)  
**Manual:** Rotate immediately via "Rotate now" button on Entra ID Applications page

### Where are rotated credentials stored?

**Azure Key Vault:**
```
autocert-<app-name>-<credential-type>-<id>
```

Your application reads from Key Vault to get the new credential.

### What happens to the old credential?

- Stored as previous version in Key Vault (for a grace period)
- Revoked on Entra ID after grace period (default: 7 days)
- Grace period lets your app switch to new credential gracefully

---

## Web UI & Access Control

### How do I access the web UI?

```
https://<function-app-name>.azurewebsites.net/
```

Requires:
- Azure AD login (Easy Auth)
- (Optional) App role if role-based access control enabled

### Can I restrict access to specific users?

Yes:
- Enable **App Service Authentication** (Easy Auth) — anyone in your tenant can access
- Enable **App Roles** — only users with specific roles can access certain features:
  - `AutoCert.Admin` — change DNS provider
  - `AutoCert.CertificateContributor` — issue/renew certs
  - `AutoCert.DistributionContributor` — manage targets
  - `AutoCert.EntraIDContributor` — rotate credentials

### Can I disable the web UI?

Not through configuration, but:
- You can use CLI or API directly (no web UI)
- Or restrict access via firewall

### How do I enable role-based access?

1. Function App → Settings → Configuration
2. Add app setting: `AutoCert__RequireAppRoles = true`
3. Assign app roles to users (Entra ID → Enterprise Applications)

---

## Monitoring & Notifications

### How do I get notified when certificates renew?

Set up webhooks (Slack, Teams, or generic HTTP):
1. Web UI → Setup page → **Webhook Endpoint**
2. Enter webhook URL
3. Configure which events trigger notifications

Supported events:
- `Completed` — certificate issued/renewed/distributed
- `Failed` — issuance/distribution failed
- `UpdateAvailable` — new version released

### How do I check if a certificate will renew?

**Web UI:**
1. Certificates page → Select cert
2. Shows issue date, expiry date, renewal date

**API:**
```
GET /api/certificates/renewals
```

### Can I monitor the bot programmatically?

Yes, via Application Insights:
```powershell
# Query certificate issuances in last 24h
az monitor app-insights query --app <app-id> --analytics-query "
traces
| where customDimensions.functionName == 'CertificateIssuanceOrchestrator'
| where timestamp > ago(24h)
"
```

Or use Azure Monitor alerts on Application Insights metrics.

---

## Troubleshooting & Support

### Where do I find logs?

**Azure Portal:**
1. Function App → Application Insights
2. Logs → Traces
3. Filter by function name or error level

**CLI:**
```powershell
az functionapp log tail --resource-group <rg> --name <app-name>
```

### My certificates aren't renewing. Why?

Check:
1. **Renewal enabled:** Settings page → Renewal window
2. **Timer function running:** Application Insights → Traces → RenewCertificates
3. **No errors in logs:** Filter by ERROR level
4. **DNS provider configured:** Settings page
5. **Certificates approaching expiry:** Certificates page → Renewal date

### My distribution is failing. Why?

Check:
1. **RBAC granted:** See the target's `access.md` under [Setup Guides](../setup/README.md)
2. **Target resource exists:** Verify name in Automation page
3. **Target online:** For Arc machines, check they're online
4. **Logs in Application Insights:** Filter by distributor class name

### Where can I get help?

1. **Read documentation:** [INDEX.md](../INDEX.md)
2. **Check troubleshooting:** [Troubleshooting Guide](README.md)
3. **Check this FAQ:** You're reading it!
4. **Review logs:** Application Insights
5. **Ask in issues/discussions:** Project issue tracker

---

## Advanced / Developer Questions

### Can I contribute to the project?

Yes! See [`CONTRIBUTING.md`](../../../CONTRIBUTING.md) for how to report bugs, build and test,
and how pull requests are handled.

### Can I modify the bot for my organization?

Yes:
- Fork the repository
- Make changes
- Build and deploy from your fork
- Deploy using `-BuildFromSource` flag

### Can I use this in a CI/CD pipeline?

Yes:
- Use `Update.ps1` (or `Deploy.ps1` for infrastructure changes) in the deploy stage
- To deploy your own builds, use `Release.ps1` in the build stage with `release.source` set to `storage`
- See [`features/deployment-releases/README.md`](../features/deployment-releases/README.md)

### What's the roadmap?

See [`CHANGELOG.md`](../../../CHANGELOG.md) for version history and release notes. Feature
requests are welcome as issues.

---

## See Also

- [Getting Started](../getting-started/README.md) — Deployment walkthrough
- [Troubleshooting](README.md) — Common issues and solutions
- [INDEX.md](../INDEX.md) — Complete documentation index
- [CONTRIBUTING.md](../../../CONTRIBUTING.md) — Contributing
- [CHANGELOG.md](../../../CHANGELOG.md) — Version history
