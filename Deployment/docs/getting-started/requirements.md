# Getting Started — Requirements

Everything you need **before** you start deploying, and before each later configuration step —
consolidated here so the rest of this guide (and [Setup Guides](../setup/README.md)) can link to a
single place instead of repeating the same checklist. For prerequisites on a *specific*
distribution target (e.g. an Application Gateway needing its own managed identity), see that
target's own `requirements.md` under [Setup Guides](../setup/README.md) instead — this page only
covers the bot's own first-time deployment and portal configuration.

## Contents

- [Before your first deployment](#before-your-first-deployment)
- [Before enabling authentication (Web GUI RBAC)](#before-enabling-authentication-web-gui-rbac)
- [Before granting RBAC permissions manually](#before-granting-rbac-permissions-manually)
- [Before configuring a DNS provider](#before-configuring-a-dns-provider)

---

## Before your first deployment

### Azure Subscription

**Owner** on the target subscription — or **Contributor plus Role Based Access Control
Administrator** (or User Access Administrator) — because the deployment creates role assignments
for the bot. Contributor alone can create the resources but not grant the bot access to them.
The deployment creates and manages:

- Resource Groups
- Function Apps (Azure Functions v4)
- Azure Key Vault
- Storage Accounts
- Role Assignments (RBAC)
- App Service Plans
- (Optional) Application Insights, Log Analytics
- Manage DNS zones (only if using Azure DNS for ACME challenges)

### Local Tools

**For one-command deployment (recommended):**

- Azure CLI 2.50+ — [install](https://learn.microsoft.com/cli/azure/install-azure-cli)
- PowerShell 7+ — [install](https://learn.microsoft.com/powershell/scripting/install/installing-powershell)

**For manual/scripted deployment, additionally:**

- .NET 10 SDK — [install](https://dotnet.microsoft.com/download)
- Node.js 22 LTS — [install](https://nodejs.org/)

Verify:

```powershell
az --version          # Should show 2.50+
pwsh --version        # Should show 7.0+
dotnet --version      # Should show 10.x (for manual deploy)
node --version        # Should show 22+ (for manual deploy)
```

### Azure Login

```powershell
az login
az account show    # Verify correct subscription
```

### DNS Provider

At least one DNS provider ready to configure, for ACME DNS-01 challenges:

- Azure DNS (recommended — simplest setup if your domains are already there)
- Cloudflare, GoDaddy, Route 53, or about a dozen other providers

You don't need credentials in hand at deployment time — DNS provider configuration happens after
the bot is running, on its web UI's **Setup** page. See
[DNS Zones & Providers](../setup/dns-zones/README.md) for the full provider list.

Once these are in place, continue to [Quick Start](quickstart.md) or
[Deployment & Setup](deployment-setup.md).

---

## Before enabling authentication (Web GUI RBAC)

- Function App already deployed (see [Before your first deployment](#before-your-first-deployment) above)
- Owner or User Access Administrator role on the Function App
- Application Administrator (or equivalent) in Entra ID, to create an app registration

This isn't optional hardening — see
[Azure Portal Setup — Web GUI RBAC](azure-setup.md#web-gui-rbac) for why every API endpoint, not
just the web UI, depends on it, and for the exact steps.

---

## Before granting RBAC permissions manually

- Owner or User Access Administrator role on the Azure resources you're granting access to
- Know the bot's managed identity principal ID:

```powershell
$identity = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv
```

Most targets' RBAC can be granted automatically instead, by registering the resource in
`Deployment/settings/*.json` and redeploying — see [Setup Guides](../setup/README.md) for how that
works, and each target's own `access.md` for the manual fallback commands.

---

## Before configuring a DNS provider

- Credentials for your DNS provider (API key, token, or username/password, depending on the provider)
- Know which DNS provider you're using

See [Azure Portal Setup — Configuring DNS Provider Access](azure-setup.md#configuring-dns-provider-access)
for the exact steps per provider, and [DNS Zones & Providers](../setup/dns-zones/README.md) for the
complete list of ~13 supported non-Azure providers.
