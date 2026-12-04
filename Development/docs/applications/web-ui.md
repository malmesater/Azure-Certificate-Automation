# Web UI Dashboard Application

Complete guide to the Vue 3 web interface for managing Azure Certificate Automation.

## Overview

The Web UI is a single-page application (SPA) that provides:
- **Configuration** of DNS providers and ACME settings
- **Certificate management** — issue, renew, revoke
- **Distribution target management** — register and monitor targets
- **Entra ID credential management** — register and rotate app credentials
- **Real-time status monitoring** — view operation progress
- **Webhook configuration** — set up notifications

## Pages

### 1. Setup Page

**Purpose:** Configure the ACME account, one or more DNS providers, and notification channels
**Access:** Automatic first load (or via menu)
**Requires role:** `AutoCert.Admin` (if role-based access enabled)

Organized into three categories in a left-sidebar layout, each saved independently:

- **ACME Client:** Directory endpoint (default: Let's Encrypt production), contact e-mail,
  External Account Binding (EAB) for CAs that require it.
- **DNS Providers:** Every configured provider is listed as its own card (Add/Edit/Remove). You
  can configure several *different* provider types side by side — e.g. Azure DNS for one zone and
  Cloudflare for another — since each certificate picks its DNS provider individually when issued.
  Adding a provider opens a dialog listing catalog entries not yet configured; editing reopens the
  same dialog pre-filled. This does **not** support two separate accounts of the *same* provider
  type (e.g. two independent Cloudflare accounts) — each provider type has one credential slot.
- **Notifications:** Webhook, service desk ticketing, and e-mail — grouped under one category, one
  Save button.

**Save behavior:**
- Saving a section stores it in Function App settings but does **not** restart the app — save as
  many sections/accounts/providers as needed first (e.g. two DNS providers and three ACME
  accounts while setting things up), then click **Restart service now** once, in the banner that
  appears after the first save, to apply everything in one restart (~30 seconds downtime) instead
  of one per save
- Secrets never returned to browser on subsequent loads

⚠️ **Important:** Secret fields appear blank after save (for security). Leave blank to keep existing value; fill in only to change.

### 2. Certificates Page

**Purpose:** Manage TLS certificates  
**Access:** After Setup is configured (or via menu)  
**Requires role:** `AutoCert.CertificateContributor` for issue/renew/revoke, or
`AutoCert.DistributionContributor` for issue/renew only (if role-based access enabled)

**Features:**

**List Certificates:**
- Shows all issued/renewed certificates
- Displays: DNS names, a **Status** column (renewal lifecycle — Scheduled, Renewing, Retrying,
  Checking, Not scheduled, Needs attention, Stopped, Not managed, Disabled, or a client-only
  Unknown fallback), issue date, expiry date
- A status summary bar above the table shows Valid/Warning/Failed/Informational counts plus a
  managed vs. not managed split; click a tile to filter the table, click it again to clear

**Issue Certificate:**
- Click **+ Issue Certificate**
- For each DNS name: type just the label (e.g. `api`) and pick the domain from a dropdown of
  configured DNS zones — the two are joined into the full name. Leave the label blank for the
  domain's apex, or use `*` for a wildcard. Click **+ Add another name** for additional SAN names.
  A domain not yet registered as a zone can still be typed manually via the dropdown's "Other" option.
- **DNS provider** auto-selects from the first row's domain when it matches a registered zone;
  override it manually if needed.
- Click **Issue**
- Status updates in real-time
- Takes 2-5 minutes (depends on DNS propagation and ACME CA)

**Renew Certificate:**
- Click **Renew** on existing certificate
- Issues new certificate for same DNS names
- Automatically distributed to all registered targets
- Usually takes 2-5 minutes

**Edit Settings:**
- Open a certificate's details drawer, click **Edit settings**
- **DNS provider:** change which provider answers the ACME DNS-01 challenge on the next renewal —
  use this after moving the domain's DNS to a new provider
- **Automatic rotation:** turn off to pause scheduled ACME renewal for this certificate only — it
  stays valid and keeps being distributed to its targets, it just won't renew on its own until
  turned back on
- No re-issuance happens; changes apply from the next scheduled or manual renewal onward

**Revoke Certificate:**
- Click **Revoke** on certificate
- Tells ACME CA to revoke certificate
- Removes from Key Vault
- **Does not** remove from targets — must delete distribution targets separately

**Monitor Progress:**
- Click **View Details** or operation ID
- See real-time status and logs
- Refresh to see latest status

### 3. Automation Page

**Purpose:** Register distribution targets  
**Access:** After certificates are issued (or via menu)  
**Requires role:** `AutoCert.DistributionContributor` (if role-based access enabled)

**Features:**

**List Targets:**
- Shows all registered distribution targets
- Displays: certificate name, target type, target name, status, last run
- Filters by certificate or target type

**Add Target:**
- Click **+ Add Target**
- **Certificate:** Select certificate to push
- **Target Type:** Select platform (App Service, Front Door, Arc machine, etc.)
- **Target details:** Resource group, site name, machine name, etc. (varies by type)
- Click **Save**

**Enable/Disable Target:**
- Toggle **Enabled** checkbox
- Disabled targets won't receive certificates on renewal
- Useful for testing or temporary pause

**Delete Target:**
- Click **Delete**
- Target no longer receives certificates
- Certificate remains in Key Vault

**Redistribute Certificate:**
- Click **Redistribute** on target
- Manually trigger distribution (normally automatic on renewal)
- Useful for testing or recovery

**Monitor Distribution:**
- Click target to see last run status
- Displays: success/failure, timestamp, error message (if failed)
- Latest logs from Application Insights

### 4. Entra ID Applications Page

**Purpose:** Manage and rotate Entra ID app credentials  
**Access:** If Entra ID rotation is configured (or via menu)  
**Requires role:** `AutoCert.EntraIDContributor` (if role-based access enabled)

**Features:**

**List Applications:**
- Shows all Entra ID applications in your tenant
- Displays: app name, app ID, app type
- Checkmark shows apps "owned by bot" (can rotate credentials)

**Sync Directory:**
- Click **Sync** button
- Discovers new apps and updates cache
- Normally runs daily (02:00 UTC)

**Register Credential for Rotation:**
- Click on app to expand
- Click **+ Add Credential**
- **Credential Type:** Select Client Secret or Certificate
- **For Certificate:** Optionally pick existing certificate from Certificates page
- Click **Save**

**Rotate Credential Now:**
- Click **Rotate** on registered credential
- Generates new secret or certificate
- Stores in Key Vault
- Updates Entra ID app
- Takes ~10 seconds

**Remove Rotation:**
- Click **Remove** on credential
- Stops automatic rotation
- Doesn't affect existing credentials

**Monitor Rotation:**
- Displays last rotation status and date
- Click for detailed logs
- See operation progress in real-time

### 5. App Proxies Page

**Purpose:** Manage Application Proxy app credentials  
**Access:** If you have Application Proxy apps configured  
**Note:** Same as Entra ID Applications, but filtered to only Application Proxy apps

---

## Access Control

### Authentication

The web UI requires Azure App Service Authentication (Easy Auth):
- Redirects unauthenticated users to Azure login
- Validates bearer token on API calls
- Supports Single Sign-On (SSO)

See [Web GUI RBAC](../../../Deployment/docs/getting-started/azure-setup.md#web-gui-rbac).

### Authorization

**Two modes:**

**Mode 1: Anyone logged in can access everything (default)**
- Enable Easy Auth only
- Any user in your Azure tenant can access all features
- Good for small teams

**Mode 2: Role-based access control (optional)**
- Enable `AutoCert__RequireAppRoles = true` in Function App settings
- Assign app roles to specific users
- Different roles for different features

**App Roles (if enabled):**

| Role | Permission |
|---|---|
| `AutoCert.Reader` | View-only access everywhere |
| `AutoCert.CertificateContributor` | Issue, renew, and revoke certificates |
| `AutoCert.DistributionContributor` | Add/edit/delete distribution targets, plus issue/renew certificates (not revoke) |
| `AutoCert.EntraIDContributor` | Rotate Entra ID app credentials, plus view-only access to certificates |
| `AutoCert.Admin` | Full access, including DNS provider and ACME settings |

**To assign roles (in Entra ID Portal):**
1. Go to Function App's app registration
2. Click **Enterprise Applications**
3. Select users
4. Assign desired roles

---

## Architecture

### Technology Stack

| Component | Technology |
|---|---|
| **Framework** | Vue 3 |
| **Language** | TypeScript |
| **Build Tool** | Vite |
| **HTTP Client** | Native Fetch API |
| **State Management** | Vue Composition API |
| **Styling** | CSS Modules or Tailwind (depending on version) |

### Build & Deployment

**Build process:**
```bash
cd src/AutoCert.App/ClientApp
npm install
npm run build
# Output: ../wwwroot/
```

**Deployment:**
- Built output in `wwwroot/` is served by the `StaticPage` HTTP function
- Catch-all route `{*path}` routes all non-API requests to SPA
- SPA handles client-side routing (Vue Router)

**Source code location:** [`src/AutoCert.App/ClientApp/`](../../src/AutoCert.App/ClientApp/)

---

## API Endpoints

The web UI calls these HTTP functions (same endpoints documented in [`functions/README.md`](../functions/README.md)):

| Feature | Method | Endpoint |
|---|---|---|
| Get settings | GET | `/api/settings` |
| Update settings | PUT | `/api/settings` |
| Get certificates | GET | `/api/certificates` |
| Issue certificate | POST | `/api/certificates` |
| Renew certificate | POST | `/api/certificates/{id}/renew` |
| Revoke certificate | DELETE | `/api/certificates/{id}` |
| Get targets | GET | `/api/distribution/targets` |
| Add target | POST | `/api/distribution/targets` |
| Update target | PUT | `/api/distribution/targets/{id}` |
| Delete target | DELETE | `/api/distribution/targets/{id}` |
| Get Entra apps | GET | `/api/app-registrations` |
| Get credentials | GET | `/api/entra/credentials` |
| Add credential | POST | `/api/entra/credentials` |
| Rotate credential | POST | `/api/entra/credentials/{appId}/{credId}/rotate` |

All endpoints require authentication (Bearer token).

---

## Troubleshooting

### Web UI shows "404 Not Found"

See [`troubleshooting/README.md#web-ui-shows-404-not-found`](../../../Deployment/docs/troubleshooting/README.md#web-ui-shows-404-not-found).

### Web UI shows "Unauthorized"

See [`troubleshooting/README.md#web-ui-shows-unauthorized`](../../../Deployment/docs/troubleshooting/README.md#web-ui-shows-unauthorized).

### Page won't load or hangs

1. Check browser console for errors (F12)
2. Clear browser cache
3. Restart Function App
4. Check Application Insights for API errors

### Settings changes don't apply

1. Saving no longer restarts the app automatically — check the Settings page for a "Restart
   service now" banner and click it
2. If you already clicked it, wait 30-60 seconds (Function App restart in progress), then refresh
   the page (F5)
3. Or manually restart Function App

### Feature disabled or missing

- If Setup page is missing: DNS provider not configured yet (expected first load)
- If Certificates missing: Configure DNS provider first
- If Automation missing: Issue at least one certificate first
- If Entra ID missing: Entra ID rotation not configured in Function App settings

---

## Customization

### Branding

Two levels:

- **Build-time branding — edit source, then redeploy.** The footer's attribution and the app's
  whole accent color scheme are build-time, not configurable at runtime:
  - Footer: `ClientApp/src/components/AppFooter.vue` — the "Created by" link to the project's
    repository, the running version, and the "Version X is available" link from `GET /api/version`.
  - Colors: `ClientApp/src/styles/tokens.css`'s "Brand palette" block — Primary
    (`--accent`/`--accent-hover`/`--accent-soft`, buttons/links/active-nav/focus rings),
    Secondary (`--secondary*`, provisional — no second brand color exists yet),
    Informational (`--status-info*`) and Functional (`--status-valid/-warning/-failed*` plus the
    legacy `--error`/`--success`/`--warning`/`--danger` aliases), each defined for light + dark.
  - Browser favicon: `ClientApp/index.html`'s `<link rel="icon">` tags +
    `ClientApp/public/branding/`.
- **Customer logo — self-service, no redeploy needed.** Settings → Branding lets you upload your
  own SVG or PNG (under 24 KB) straight from the browser; it's stored as one more application
  setting (`AutoCert__Branding__CustomLogoDataUri`, same "saved now, applied on next
  restart" flow as every other setting) and rendered in the top nav bar, alongside the product's
  own brand mark. See `Options/BrandingOptions.cs` / `Services/AppSettingsService.Branding.cs`.

### Adding Features

See [CONTRIBUTING.md](../../../CONTRIBUTING.md) for development guidelines. Web UI is part of the main solution:

```powershell
# Build solution (includes web UI)
dotnet build .\AutoCert.slnx

# Build only web UI
cd src\AutoCert.App\ClientApp
npm run build
```

---

## See Also

- [Getting Started](../../../Deployment/docs/getting-started/README.md) — First-time setup
- [Functions Reference](../functions/README.md) — API endpoints
- [Features — Web UI](../../../Deployment/docs/features/web-ui/README.md) — Technical deep dive
- [Troubleshooting](../../../Deployment/docs/troubleshooting/README.md) — Common issues
