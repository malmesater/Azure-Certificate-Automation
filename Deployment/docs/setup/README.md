# Setup Guides

Everything you need to install, configure, and grant access for each distribution target and
integration Azure Certificate Automation supports — organized one folder per target.

This section covers **anything you configure yourself**: settings files, Azure CLI commands,
Azure Portal steps, and the web UI. For how a feature behaves once it's running (architecture,
code components, internal lifecycle), see [Applications](../../../Development/docs/applications/README.md) and
[Features](../features/README.md) instead.

> **Looking for who can sign in to the web UI?** Every "RBAC" mentioned below is the **bot's own**
> permission on your Azure resources (e.g. "Website Contributor" on an App Service site) — a
> completely separate thing from who is allowed to open the web UI and what they can do there. For
> that, see [Web GUI RBAC](../getting-started/azure-setup.md#web-gui-rbac) instead.

> **Before registering a target, check its `requirements.md` first** — the one-time manual
> prerequisites on the target resource itself (identity attachment, tier/SKU minimums, DNS,
> ingress, and similar), one file per target, living in that target's own folder. This page and
> each target's `access.md` cover what the *bot* needs; `requirements.md` covers what the *target
> resource* needs.

## Available Setup Guides

| Target | Distribution target type(s) | Setup Guide |
| --- | --- | --- |
| **App Service Sites** | `azure.app-service` | [app-services/](app-services/README.md) |
| **Application Gateways** | `azure.application-gateway` | [application-gateways/](application-gateways/README.md) |
| **API Management** | `azure.api-management` | [api-management/](api-management/README.md) |
| **Front Door / CDN Profiles** | `azure.front-door` | [azure-front-doors/](azure-front-doors/README.md) |
| **Container Apps** | `azure.container-apps` | [container-apps/](container-apps/README.md) |
| **Azure Kubernetes Service (AKS)** | `azure.aks` | [aks/](aks/README.md) |
| **Arc-Enabled Machines** (Linux/Windows) | `arc.linux.nginx`, `arc.linux.apache2`, `arc.windows.iis` | [azure-arc-machines/](azure-arc-machines/README.md) |
| **Native Azure Virtual Machines** (Linux/Windows) | `azure.vm.linux.nginx`, `azure.vm.linux.apache2`, `azure.vm.windows.iis` | [azure-virtual-machines/](azure-virtual-machines/README.md) |
| **DNS Zones & Providers** | Azure DNS, Azure Private DNS, and ~13 non-Azure providers | [dns-zones/](dns-zones/README.md) |
| **Enterprise Deployment Mode** | VNet, private endpoints, Easy Auth (`Deploy.ps1 -Enterprise`) | [enterprise/](enterprise/README.md) |
| **Entra ID Credential Rotation** | Graph permissions, app ownership | [entra-id/](entra-id/README.md) |

Each guide (except Enterprise, which is one connected topic) follows the same four-file layout:

- **`requirements.md`** — one-time, manual prerequisites on the target resource itself (things the
  bot cannot automate) — what used to be each target's own `installation.md`. Complete this before
  registering the target in the web UI.
- **`README.md`** — what it does, the distribution target type(s), and a quick-reference table
- **`access.md`** — RBAC roles, auto-configuration via `Deployment/settings/*.json`, and manual CLI grants
- **`configuration.md`** — registering the target in the web UI, and how to verify it worked
- **`troubleshooting.md`** — common errors and how to resolve them

## How Permissions Work

The bot never gets standing access to "every DNS zone" or "every App Service site" in the
subscription. Instead:

1. **You explicitly register** each resource in the relevant array in
   [`Deployment/settings/default.settings.json`](../../settings/templates/default.settings.example.json) (or a
   dedicated settings file — see each target's `access.md`).
2. **The bot receives narrowly-scoped permissions** via Bicep, one resource at a time, on the next
   `Deployment/Deploy.ps1` run.
3. **Removing the config does NOT revoke access.** Deployments run in ARM's incremental mode,
   which only adds/updates resources — it never deletes a role assignment just because the entry
   that created it disappeared. To actually revoke access, delete the role assignment directly:

   ```powershell
   az role assignment delete --assignee <principal-id> --scope <resource-id> --role "<role name>"
   ```

### The Other Direction: Target → Key Vault

Most targets also read the certificate from Key Vault themselves, with their own identity. That
grant follows one rule for every target type: **the bot's own vault, plus only the vaults listed in
that target's own `keyVaults`**. A vault dedicated to one target is never readable by another. See
[Target → Key Vault Access](key-vault-access.md).

## Always Granted (No Configuration Needed)

These are granted automatically, to every deployment, regardless of which targets you register:

| Resource | Role(s) | Scope | Why |
| --- | --- | --- | --- |
| The bot's own Key Vault | Key Vault Certificates Officer, Key Vault Secrets Officer, Key Vault Contributor | The vault | Store/read/renew certificates; store/read rotated Entra ID credentials; link `Microsoft.Web/certificates` back to the vault |
| The Function App itself | Website Contributor | The Function App | Update its own app settings (DNS/ACME config) and restart itself |
| Release storage account (`release.source` `storage` only) | Storage Blob Data Reader | The storage account | Read release metadata for the daily update check. With `github` the check reads the public GitHub Releases API and nothing is granted |

If you suspect one of these is missing:

```powershell
$principalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv
az role assignment list --assignee-object-id $principalId --query "[].roleDefinitionName"
```

## Granting Permissions: Three Methods

| Method | Best for |
| --- | --- |
| **Azure Portal** — resource → **Access Control (IAM)** → **+ Add** → **Add role assignment** | One-off grants, or when you're not comfortable with the CLI yet |
| **Azure CLI** (`az role assignment create`) — see each target's `access.md` for exact commands | Scripting, one-time manual re-grants |
| **Bicep / `Deployment/Deploy.ps1`** — register the resource in `Deployment/settings/*.json` and redeploy | The recommended, reproducible way — this is what each target's `access.md` documents first |

Don't combine them for the same role on the same resource. If a role was granted by hand (Portal or
CLI) and the resource is later added to the settings file, the deployment fails with
`RoleAssignmentExists`. Delete the manual assignment and redeploy. See
[Deploy fails with "RoleAssignmentExists"](../troubleshooting/README.md#deploy-fails-with-roleassignmentexists).

## General Troubleshooting

| Symptom | Likely cause |
| --- | --- |
| **"Insufficient permissions" / "This request is not authorized"** | Bot's managed identity is missing the role for that specific resource — see the target's `access.md` |
| **Certificate issuance fails with "Access Denied"** | Bot can't create the ACME `_acme-challenge` DNS TXT record — see [DNS Zones](dns-zones/README.md) |
| **Distribution fails with "Resource not found"** | Target isn't registered in the relevant settings file, or the name/resource group is wrong |
| **Existing Key Vault, but nothing works** | Confirm the vault has RBAC authorization turned on, not access policies: `az keyvault show --name <vault-name> --query "properties.enableRbacAuthorization"` must return `true` |

## See Also

- [Getting Started](../getting-started/README.md) — first-time deployment walkthrough
- [Azure Portal Setup](../getting-started/azure-setup.md) — initial Azure/Entra ID portal configuration
- [Web GUI RBAC](../getting-started/azure-setup.md#web-gui-rbac) — who can sign in to the web UI and what they can do there (distinct from this page's bot-to-Azure-resource RBAC)
- [Applications](../../../Development/docs/applications/README.md) — how each bot component works internally
- [Troubleshooting](../troubleshooting/README.md) — general issues and FAQ
