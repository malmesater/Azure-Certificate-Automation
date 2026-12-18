# Azure Portal Setup Guide

Step-by-step guide to configure Azure and Entra ID settings for Azure Certificate Automation.

## 📋 Table of Contents

1. [Web GUI RBAC](#web-gui-rbac)
2. [Granting RBAC Permissions](#granting-rbac-permissions)
3. [Configuring DNS Provider Access](#configuring-dns-provider-access)
4. [Setting Up Managed Identity](#setting-up-managed-identity)
5. [Entra ID Application Registration](#entra-id-application-registration)
6. [Post-Deployment Verification](#post-deployment-verification)

---

## Web GUI RBAC

Who can sign in to the web UI, and what they're allowed to do once they're in, is controlled by
Azure App Service Authentication (Easy Auth) plus five Entra ID app roles — configured with the
same script and the same roles the `-Enterprise` deployment path uses; there is
no separate, weaker "standard mode" authentication setup any more.

> **⚠️ Required for production, not just the UI.** Every API endpoint — not only the web UI —
> depends on Easy Auth being genuinely enabled here. A standard deployment left without it is not
> a supported production posture: with no identity provider in front of it, the bot has no way to
> tell a real caller from anyone else on the internet. This isn't optional hardening; treat it as
> a required deployment step, same as configuring DNS provider access.

### Roles

Five Entra ID app roles, shaped around actual job functions rather than one-role-per-action, gate
everything in the web UI and API — every action needs at least one of these assigned to the caller
(a user, or a group the caller belongs to). **The web UI only shows the sections a caller's roles
grant** — a `CertificateContributor` sees just Certificates, an `EntraIDContributor` sees Entra ID
+ Certificates (read-only there), and so on; holding more than one role/group shows the union of
what each grants.

| Role | Assign to whoever should be able to... |
| --- | --- |
| `AutoCert.Reader` | View everything — certificates, distribution targets, Entra ID credential targets, DNS zones, and settings — no changes. The minimum anyone needs just to open the UI. |
| `AutoCert.CertificateContributor` | Request new certificates, trigger renewals, **and revoke** certificates |
| `AutoCert.DistributionContributor` | Add, edit, and remove certificate distribution targets, and request new certificates / trigger renewals — but **not** revoke |
| `AutoCert.EntraIDContributor` | Add, edit, remove, and rotate Entra ID App Registration / Enterprise Application secrets and certificates, plus view existing certificates |
| `AutoCert.Admin` | Full access to everything, including the bot's own ACME/DNS/notification/access-control settings. If you can change the automation's settings, you are an admin. |

These are defined once, in [`docs/setup/enterprise/app-roles.json`](../setup/enterprise/app-roles.json)
(shared by both deployment modes despite the folder name) — step 1 below loads them onto the app
registration. (A sixth, disabled `RevokeCertificate` entry also lives in that file — a retired
role kept only because Entra rejects deleting a role with existing assignments; never assign it.)

### Prerequisites

See [Requirements — Before enabling authentication](requirements.md#before-enabling-authentication-web-gui-rbac).

### Step-by-Step

#### 1. Create the app registration

```powershell
.\Deployment\Pre-install.ps1
```

This creates an Entra ID app registration with the five [roles](#roles) above, creates the app's
service principal, sets `appRoleAssignmentRequired = true` on it (so nobody can sign in without
one of the roles assigned), assigns roles to any Entra Security Groups listed in
`Deployment/settings/securitygroups.settings.json` (see [below](#assigning-security-groups-to-roles) —
empty by default, so this step is a no-op until you fill it in), and prints the tenant ID and
application (client) ID to paste into step 2. Safe to re-run — it updates the existing registration
by display name rather than creating a duplicate. Pass `-FunctionAppHostname <hostname>` once the
bot is deployed to also register Easy Auth's own callback redirect URI
(`https://<hostname>/.auth/login/aad/callback`, registered under the **Web** platform — not
Single-Page Application, even though the web UI is a SPA, since Easy Auth redeems the
authorization code server-side; omit it on a first run, before you know the hostname, and re-run
later).

This script does **not** create Entra Security Groups, assign roles to individual users, or grant
admin consent — see the script's own `-?`/`Get-Help` output and the "Still to do" list it prints at
the end.

> **No Application Administrator role yourself?** This script only needs Graph/Entra permissions —
> nothing Azure-resource-specific — so it's safe to hand the whole repo (or just this one script
> plus `docs/setup/enterprise/app-roles.json`) to your organisation's Entra admin and have them run
> it, then send you back the printed tenant ID/client ID for step 2. If your organisation also
> won't let this deployment create Entra Security Groups (a common restriction — naming
> conventions and group lifecycle are often owned centrally), have that same admin create the
> groups and continue with the next section.

#### Assigning security groups to roles

Add one entry per (group, role) pair to `Deployment/settings/securitygroups.settings.json`, then
(re-)run `.\Deployment\Pre-install.ps1` — it reads this file and applies every assignment to
the app's service principal via Microsoft Graph, skipping ones already assigned:

```json
{
  "roleAssignments": [
    { "groupObjectId": "11111111-2222-3333-4444-555555555555", "role": "Reader", "displayName": "All Staff" },
    { "groupObjectId": "22222222-3333-4444-5555-666666666666", "role": "CertificateContributor", "displayName": "Certificate Operators" },
    { "groupObjectId": "33333333-4444-5555-6666-777777777777", "role": "DistributionContributor", "displayName": "Platform Team" },
    { "groupObjectId": "66666666-7777-8888-9999-000000000000", "role": "Admin", "displayName": "Platform Admins" }
  ]
}
```

- **`groupObjectId`** — the Entra Security Group's **Object Id** (Entra admin center → **Groups** →
  your group → **Overview** → copy **Object Id**; not the group's name, and not its Application ID).
- **`role`** — one of the five [role](#roles) names, with or without the `AutoCert.` prefix
  (`"Reader"` and `"AutoCert.Reader"` both work). An unrecognised or retired role name fails
  the script with the list of valid names, rather than silently doing nothing.
- **`displayName`** — optional; a label for your own reference in this file only, not sent to Entra.

A group needing more than one role gets one entry per role, and two different groups can share the
same role (e.g. if you keep separate "issue" and "revoke" groups, both just point at
`CertificateContributor` now that they're merged — no group membership changes needed).
`roleAssignments` defaults to `[]` (nothing to do, same as if the file were absent) — leave it
empty to keep assigning roles to individual users by hand in the Entra admin center instead,
described in step 4 below.

This deployment cannot create the security groups themselves — an Entra admin creates them (or
you reuse existing ones) and gives you their Object IDs to paste in here.

#### 2. Fill in `Deployment/settings/default.settings.json`

Put the tenant ID and client ID step 1 printed into the `authentication` section:

```json
"authentication": {
  "tenantId": "<Directory (tenant) ID>",
  "clientId": "<Application (client) ID>",
  "allowedAudiences": [],
  "requireAppRoles": true
}
```

#### 3. Redeploy

Run `Deployment/Deploy.ps1` again (no `-Enterprise` needed) — this deploys App Service Authentication
in front of the Function App and activates the app-role checks, driven entirely by the settings
you just filled in. No Azure Portal configuration is needed.

#### 4. Assign roles and verify

1. If `Deployment/settings/securitygroups.settings.json` had entries, step 1 already assigned those
   groups' roles for you — check the script's output. For any individual user, or if you're
   assigning by hand entirely: Entra admin center → **Enterprise applications** → this app →
   **Users and groups** → assign at least the **Reader** role to every user who should operate the
   bot, plus whichever of the other four roles they need.
2. Grant admin consent if your tenant requires it (same page → **Permissions**).
3. Open the Function App's web UI: `https://<function-app-name>.azurewebsites.net/`. It should
   redirect to an Entra ID sign-in page; after signing in with an account that holds at least the
   Reader role, you should see the Setup page (DNS configuration).

✅ **Authentication enabled!**

---

## Granting RBAC Permissions

The bot's managed identity needs access to specific Azure resources.

### Prerequisites

See [Requirements — Before granting RBAC permissions manually](requirements.md#before-granting-rbac-permissions-manually).

### Find the Bot's Managed Identity

```powershell
$functionAppName = "contoso-func-autocert-sc-01-p"
$resourceGroup = "contoso-rg-bot-p"

$identity = az functionapp identity show `
  --name $functionAppName `
  --resource-group $resourceGroup `
  --query principalId -o tsv

Write-Host "Principal ID: $identity"
```

### Grant Permissions in Portal

#### For Azure DNS zones (if using Azure DNS for ACME)

1. Go to the DNS Zone resource
2. Click **Access Control (IAM)** in left menu
3. Click **+ Add** → **Add role assignment**
4. Select role: **DNS Zone Contributor**
5. **Assign access to:** Keep as "User, group, or service principal"
6. **Select members:** Search for the Principal ID (or function app name)
7. Click **Review + assign**

#### For App Service sites (if distributing certificates)

1. Go to the App Service site resource
2. Click **Access Control (IAM)**
3. Click **+ Add** → **Add role assignment**
4. Select role: **Contributor**
5. **Assign access to:** Keep as "User, group, or service principal"
6. **Select members:** Search for the Principal ID
7. Click **Review + assign**

#### For Front Door profiles (if distributing to CDN)

1. Go to the Front Door profile
2. Click **Access Control (IAM)**
3. Click **+ Add** → **Add role assignment**
4. Select role: **Front Door Standard/Premium Standard**
5. **Assign access to:** Keep as "User, group, or service principal"
6. **Select members:** Search for the Principal ID
7. Click **Review + assign**

#### For Key Vault (usually auto-configured)

⚠️ **Usually already configured** by the deployment — verify:

1. Go to your Key Vault
2. Click **Access Control (IAM)**
3. Look for the bot's principal (function app name)
4. Should have: **Key Vault Certificates Officer**, **Key Vault Secrets Officer**, **Key Vault Contributor**

If missing, add them the same way as above.

#### For additional managed Key Vaults (multi-vault deployments)

The bot can fully manage certificates — issue, renew, and distribute — in more than just its own
vault. Add each additional, pre-existing vault to `Deployment/settings/default.settings.json`'s
`managedKeyVaults` array (`resourceGroup` + `name`, `subscriptionId` only if it's in a different
subscription) and redeploy: `Deployment/Deploy.ps1` grants the bot's identity the same three roles
listed above, scoped to exactly that vault. New certificates can then be issued directly into it
(selectable in the web UI's "Add certificate" dialog once more than one vault is configured), and
existing certificates already in it are picked up and renewed automatically by the daily renewal
timer — no Event Grid subscription is created on these vaults, so no additional permission beyond
the three roles above is ever needed.

---

## Configuring DNS Provider Access

The bot needs credentials for your DNS provider to perform ACME DNS-01 challenges.

### Prerequisites

See [Requirements — Before configuring a DNS provider](requirements.md#before-configuring-a-dns-provider).

### In the Web UI (Recommended)

This is the easiest method and handles secret encryption automatically.

1. Open web UI: `https://<function-app-name>.azurewebsites.net/`
2. Click **Setup** (or if not shown, complete authentication first)
3. Select your DNS provider from the dropdown:
   - **Azure DNS** — (if domains are in Azure DNS)
   - **Cloudflare** — (if domains are on Cloudflare)
   - **Route 53** — (if domains are on AWS)
   - **GoDaddy**, **OVH**, **Gandi**, etc.
   - See [DNS Zones & Providers](../setup/dns-zones/README.md) for the complete list

4. Fill in provider-specific fields:
   - **Azure DNS:** Subscription ID (usually auto-filled)
   - **Cloudflare:** API Token
   - **Route 53:** AWS Access Key ID and Secret
   - **GoDaddy:** API Key and Secret
   - See your provider's section below

5. **ACME Endpoint:** 
   - Default: `https://acme-v02.api.letsencrypt.org/directory` (production)
   - Or `https://acme-staging-v02.api.letsencrypt.org/directory` (staging for testing)

6. **Contact email:** Your email for Let's Encrypt notifications

7. Click **Save**

✅ **DNS provider configured!**

### Azure DNS (if using Azure DNS)

**In Setup page:**

1. Select **Azure DNS** or **Azure Private DNS** from dropdown
2. **Subscription ID:** Select or enter your subscription
3. **DNS Zones:** (optional) Pin specific zones to avoid ambiguity
4. Click **Save**

**RBAC required:** The bot needs **DNS Zone Contributor** role on each zone (see [Granting RBAC Permissions](#granting-rbac-permissions) above).

### Cloudflare

**In Setup page:**

1. Select **Cloudflare** from dropdown
2. **API Token:** 
   - Go to [Cloudflare Dashboard](https://dash.cloudflare.com) → My Profile → API Tokens
   - Click **Create Token**
   - Use template: **Edit zone DNS**
   - Permissions: Zone, DNS, Edit
   - Zone Resources: Specific zones (select your domains)
   - Click **Create Token**
   - Copy token and paste in Setup page
3. Click **Save**

### Route 53 (AWS)

**In Setup page:**

1. Select **Route 53** from dropdown
2. **Access Key ID:** Your AWS IAM user access key
3. **Secret Access Key:** Your AWS IAM user secret
4. Click **Save**

**IAM policy needed:** Your AWS IAM user needs `route53:ListHostedZones`, plus
`route53:ListResourceRecordSets` and `route53:ChangeResourceRecordSets` on your zones. See the
[policy in the DNS Providers Reference](../setup/dns-zones/dns-providers.md#route-53-aws).

### GoDaddy

**In Setup page:**

1. Select **GoDaddy** from dropdown
2. **API Key:** From GoDaddy Developer Portal
3. **API Secret:** From GoDaddy Developer Portal
4. Click **Save**

### Other Providers

See [DNS Providers Reference](../setup/dns-zones/dns-providers.md) for OVH, Gandi, DNS Made
Easy, TransIP, United Domains, Regfish, Ionos, PowerDNS, Akamai Edge DNS, and Custom DNS
(webhook) — each has specific credential requirements.

---

## Setting Up Managed Identity

### System-Assigned (Recommended, Default)

**Already configured by default.** Verify:

1. Go to your Function App in Azure Portal
2. In left menu, click **Identity**
3. **Status:** Should show **On** (System assigned)

✅ **No action needed.**

### User-Assigned Identity (Optional)

Only if you configured `Deployment/settings/naming.settings.json` with user-assigned identity.

1. Create a User-Assigned Managed Identity:
   ```powershell
   az identity create `
     --name "contoso-mi-autocert-sc-01-p" `
     --resource-group "contoso-rg-bot-p"
   ```

2. In Azure Portal, go to Function App → **Identity**
3. Click **User assigned** tab
4. Click **+ Add**
5. Select the identity you created
6. Click **Add**

---

## Entra ID Application Registration

Required only if you want the bot to rotate Entra ID application credentials (client secrets and
certificates). This isn't a Portal walkthrough like the sections above — it's a Graph API
permission grant plus a per-object ownership grant, with an optional dedicated reader app and
sub-tenant support. See **[Entra ID Credential Rotation — Setup Guide](../setup/entra-id/README.md)**
for the full step-by-step, including exact CLI commands.

✅ Once [Entra ID — Requirements](../setup/entra-id/requirements.md) is complete, Entra ID credential
rotation is configured.

---

## Post-Deployment Verification

### Checklist

- [ ] Web UI accessible and authenticated
- [ ] DNS provider configured (Setup page shows credentials)
- [ ] Managed identity exists and is assigned to Function App
- [ ] RBAC roles granted to bot's principal for target resources
- [ ] (Optional) Entra ID app registration created and secrets stored

### Test Certificate Issuance

1. Open web UI: `https://<function-app-name>.azurewebsites.net/`
2. Click **Certificates**
3. Click **Add Certificate**
4. Enter test domain: `test.yourdomain.com` (or your domain)
5. Click **Issue**
6. Status should show "Processing" → "Completed"
7. Certificate should appear in list with issue/expiry dates

If failed, check:
- DNS provider credentials (Setup page)
- DNS zone accessible to bot (RBAC)
- Domain ownership verified

### Troubleshooting

| Issue | Solution |
|-------|----------|
| **Web UI shows "Unauthorized"** | Enable authentication (see [Web GUI RBAC](#web-gui-rbac)) |
| **Certificate issuance fails** | Check DNS provider credentials; verify RBAC roles |
| **Can't see web UI** | Verify Function App started (`az functionapp start`) |
| **RBAC role assignment fails** | Ensure you have Owner/User Access Administrator role |

---

## Next Steps

1. ✅ Azure Portal configured
2. 👉 [Add your first certificate](quickstart.md#3-add-your-first-certificate)
3. 👉 [Set up distribution targets](../setup/README.md)
4. 👉 [Configure notifications](../features/notifications/README.md)

---

**See also:**
- [`../setup/README.md`](../setup/README.md) — Complete RBAC reference, all distribution targets
- [`../setup/dns-zones/README.md`](../setup/dns-zones/README.md) — All DNS providers
- [`../setup/entra-id/README.md`](../setup/entra-id/README.md) — Graph API permissions for Entra ID credential rotation
