# Enterprise Deployment Mode

`Deployment/Deploy.ps1 -Enterprise` deploys the bot aligned with the [Azure Well-Architected
Framework](https://azure.microsoft.com/en-us/solutions/well-architected) and [Enterprise
Scale](https://github.com/Azure/Enterprise-Scale/wiki/What-is-Enterprise-Scale) landing zones —
your own VNet, private endpoints instead of a public endpoint, no storage account keys, App
Service Authentication in front of the API, and diagnostics into a platform-owned Log Analytics
workspace.

It is entirely opt-in. Deploying without `-Enterprise` produces the exact same standard,
publicly-reachable topology the bot has always had — nothing in this document changes that path.

There are two ways to deploy it:

- **From GitHub, in the Azure portal.** Use the **Deploy to Azure (Enterprise)** button: a form
  asks for everything below and deploys the latest published release. Your network must let
  AutoCert reach GitHub. See [Deploy to Azure from GitHub](#deploy-to-azure-from-github).
- **With `Deploy.ps1 -Enterprise`.** This uses the settings files and can deploy from your own
  release storage account, so nothing has to come from GitHub. The rest of this document
  describes this path.

Either way, run `Deployment/Pre-install.ps1` first.

> **Live and reserved settings.** The table in [What each field controls](#what-each-field-controls)
> marks every setting **Live** or **Reserved** — a *Reserved* field is validated and safe to fill
> in now, but has no effect on the deployment yet.

## Table of contents

1. [Prerequisites](#prerequisites)
2. [Deploy to Azure from GitHub](#deploy-to-azure-from-github)
3. [Setup](#setup)
4. [What each field controls](#what-each-field-controls)
5. [Deploying](#deploying)
6. [Migrating an existing deployment](#migrating-an-existing-deployment)
7. [Verifying](#verifying)
8. [Troubleshooting](#troubleshooting)

---

## Prerequisites

Enterprise mode brings your own network and identity platform rather than provisioning them —
in an Enterprise Scale landing zone these are owned by the platform team, not the application
team deploying the bot. Before running `-Enterprise` you need:

| What | Owned by | Notes |
| --- | --- | --- |
| An existing VNet with two subnets | Platform team | See [Networking](#networking) below for exactly what each subnet needs. The deployment can create the private endpoint subnet if it's missing |
| A Log Analytics workspace | Platform team | Centralised logging — Enterprise deployments never create their own |
| An Entra ID app registration for the web UI | You or your Entra admins | `Deployment/Pre-install.ps1` creates it, including the five app roles — see [Authentication](#authentication) below |
| (If `privateDnsZones.mode` is `existing`) five Private DNS zones, linked to the VNet | Platform team | The standard Azure public-cloud names, unless you're in a sovereign cloud |

### Networking

Two subnets in the VNet, and they must be different subnets:

- **Integration subnet** (`network.integrationSubnetName`) — used for the Function App's
  outbound VNet integration. Must be empty of other resources and delegated to
  `Microsoft.App/environments` (Flex Consumption's requirement):

  ```powershell
  az network vnet subnet update `
    --resource-group <vnet-resource-group> `
    --vnet-name <vnet-name> `
    --name <integration-subnet-name> `
    --delegations Microsoft.App/environments
  ```

- **Private endpoint subnet** (`network.privateEndpointSubnetName`) — holds the bot's five
  inbound private endpoints (Function App, Key Vault, and storage blob/queue/table). Needs
  `privateEndpointNetworkPolicies` disabled if you want
  NSG/route-table policies to *not* apply to the endpoints (Azure's current default already
  allows private endpoints either way; disable it only if your organisation's baseline requires
  it).

  If the private endpoint subnet doesn't exist yet, the deployment can create it: set
  `network.privateEndpointSubnetAddressPrefix` to a free range in the VNet (for example
  `10.0.1.0/27`; `/28` is the smallest that fits), or pick **Create a new subnet** in the portal
  form. The new subnet gets a network security group and a route table attached, and private
  endpoint network policies enabled so both apply to the endpoints' traffic:

  - Both are placed in the **VNet's** subscription and resource group, next to the network, not
    with AutoCert's resources.
  - Their names come from `network.privateEndpointSubnetNsgName` and
    `network.privateEndpointSubnetRouteTableName` (or the form's fields). Empty means AutoCert's
    naming standard: `<prefix>-nsg-autocert-pe-<region>-<instance>-<env>` and
    `<prefix>-rt-autocert-pe-<region>-<instance>-<env>` (see
    [Resource naming](../../reference/naming.md)).
  - A name that already exists in the VNet's resource group is attached as it is and never
    modified. Any other name is created: the NSG with Azure's default rules only (traffic from
    the virtual network and peered networks is allowed, inbound internet traffic is denied), the
    route table empty, for the platform team to add routes to.

  Creating them needs Network Contributor on the VNet's resource group, and an Azure Policy that
  denies new subnets, NSGs or route tables blocks it. In both cases, ask the platform team to create
  the subnet instead. An existing subnet is never changed: `Deploy.ps1` ignores the prefix (and the
  two names) when the subnet is already there. The integration subnet is never created for you.

`Deployment/Deploy.ps1 -Enterprise` checks the integration subnet's delegation and both subnets'
existence with read-only `az` calls before deploying anything — see
[Troubleshooting](#troubleshooting) for what it reports when something's missing.

---

## Deploy to Azure from GitHub

[![Deploy to Azure (Enterprise)](https://aka.ms/deploytoazurebutton)](https://portal.azure.com/#create/Microsoft.Template/uri/https%3A%2F%2Fraw.githubusercontent.com%2Fmalmesater%2FAzure-Certificate-Automation%2Fmain%2FDeployment%2Finfrastructure%2Fportal.json/uiFormDefinitionUri/https%3A%2F%2Fraw.githubusercontent.com%2Fmalmesater%2FAzure-Certificate-Automation%2Fmain%2FDeployment%2Finfrastructure%2FuiFormDefinition.enterprise.json)

The Enterprise button deploys the same topology as `Deploy.ps1 -Enterprise`, from the Azure
portal, running the latest release published on GitHub. It uses the same template as the standard
button ([`portal.json`](../../../infrastructure/portal.json)) with its own form
([`uiFormDefinition.enterprise.json`](../../../infrastructure/uiFormDefinition.enterprise.json)).
You need the [prerequisites](#prerequisites) above in place first.

### GitHub must be reachable

With this path, AutoCert's code comes from GitHub, both at deployment and at every update:

- The deployment fetches the release package from GitHub Releases
  (`github.com/malmesater/Azure-Certificate-Automation/releases/...`).
- `Update.ps1` fetches newer packages from the same place.
- The app checks `api.github.com` once a day for new releases and shows them in the web UI.

If your firewall routes AutoCert's outbound traffic, it must allow the GitHub destinations in the
[firewall allowlist](firewall-allowlist.md#release-checks).

If your organisation does not allow AutoCert to reach GitHub, do not use the button. Deploy with
`Deploy.ps1 -Enterprise` from a release storage account of your own instead (`release.source`
`storage` in `release.settings.json`, published with `Development/Release.ps1`). The deployment and
updates then stay inside your own Azure environment. See
[Deployment settings files](../../reference/configuration.md#deployment-settings-files).

### 1. Run Pre-install.ps1 first

Run `Deployment/Pre-install.ps1` **before** you open the form. The form only references an
existing app registration: a template cannot create one, and without it nobody can sign in to
AutoCert. The easiest place to run the script is Azure Cloud Shell (PowerShell), which is already
signed in:

```powershell
git clone https://github.com/malmesater/Azure-Certificate-Automation.git
./Azure-Certificate-Automation/Deployment/Pre-install.ps1
```

It creates the app registration with AutoCert's app roles and prints the **Application (client)
ID**. Copy that ID — the form asks for it. You need a role that can create app registrations
(for example Application Administrator). If you don't have one, hand the script to an Entra admin,
as described in [Setup](#setup) step 2.

The app registration must be in the same tenant as the subscription you deploy to. To use one in
another tenant, deploy with `Deploy.ps1 -Enterprise` instead.

### 2. Fill in the form

| Step | What you choose | Notes |
| --- | --- | --- |
| Basics | Subscription, region, names | Same naming as the standard button, see [Resource naming](../../reference/naming.md). The virtual network must be in the region you pick |
| Network | Virtual network, integration subnet, private endpoint subnet | Lists every virtual network in the region that you can read, in any subscription. The integration subnet list only shows subnets delegated to `Microsoft.App/environments`; the private endpoint list only shows subnets without a delegation. Choose **Create a new subnet** to have the deployment add the private endpoint subnet (name and a free address range; the form shows the VNet's address space and the ranges already in use), with an NSG and a route table in the VNet's resource group: leave their names empty for AutoCert's standard names, or give your own (an existing one is attached unchanged) |
| Private DNS | Who registers the private endpoints, and the zones' resource group | The form checks which of the five `privatelink` zones exist and are linked to your virtual network. Missing ones are created and linked, as with `Deploy.ps1` |
| Monitoring | Log Analytics workspace, alert receivers | An existing (central) workspace, or a new one in AutoCert's resource group |
| Security | Client ID from Pre-install.ps1, managed identity, storage and Key Vault protection | The form only checks that the client ID is a GUID; it does not look the app registration up. Copy the Application (client) ID, not the object ID. Purge protection must be confirmed, the same as `-AcceptPurgeProtection` |

The account that deploys needs, besides Owner (or Contributor plus Role Based Access Control
Administrator) on the subscription: join permission on the virtual network (Network Contributor
if the form creates the private endpoint subnet), and Private DNS Zone Contributor on the zones'
resource group if any zone or link has to be created.

Some things are only available through `Deploy.ps1 -Enterprise`: a sovereign cloud's zone names,
placing a new workspace in a central resource group, the release storage path above, and moving an
**existing** installation to Enterprise mode (see
[Migrating an existing deployment](#migrating-an-existing-deployment)) — `Deploy.ps1` checks
things the form cannot, such as the storage account's current redundancy.

### 3. After the deployment

`Deploy.ps1` does some of these for you; after the portal you do them yourself, for example in
Cloud Shell. The deployment's **Outputs** show the Function App's name and host name.

1. **Register the sign-in redirect URI** by running Pre-install.ps1 again with the host name:

   ```powershell
   ./Azure-Certificate-Automation/Deployment/Pre-install.ps1 -FunctionAppHostname <function-app>.azurewebsites.net
   ```

2. **Assign app roles** to the people or groups who should use AutoCert (Entra admin center →
   Enterprise applications → *AutoCert API* → Users and groups). Nobody can sign in without one.
3. **Make AutoCert owner of its own app registration**, and of every app registration whose
   credentials it should rotate:

   ```powershell
   $principalId = az functionapp identity show --resource-group <resource-group> --name <function-app> --query "userAssignedIdentities.*.principalId | [0]" -o tsv
   az ad app owner add --id <client-id> --owner-object-id $principalId
   ```

4. **Grant Microsoft Graph permissions** to AutoCert's managed identity, if you use the Entra ID
   features. See [Entra ID requirements](../entra-id/requirements.md).
5. **Grant access to what AutoCert manages** — DNS zones, App Services, Front Door and so on. See
   [Granting RBAC permissions](../../getting-started/azure-setup.md#granting-rbac-permissions).

The web UI has no public endpoint: open it from a machine inside your network (or connected to it).
Then check the result with [Verifying](#verifying).

### Updating

When a newer release is published, the web UI's footer shows "Version X is available" to
everyone who signs in. To update, use the **Update from GitHub** button (see
[Updating from the Azure portal](../../getting-started/deployment-setup.md#updating-from-the-azure-portal)),
or `Update.ps1`. Both only replace the code and leave every setting made in the web UI untouched:

```powershell
az account set --subscription <subscription-id>
./Azure-Certificate-Automation/Deployment/Update.ps1 -ResourceGroup <resource-group> -FunctionAppName <function-app>
```

Run `git pull` in the clone first so the scripts are current. **Do not** use the Deploy to Azure
(Enterprise) button again to update an existing installation: a redeploy from the portal sets the Function
App's app settings back to the template's, and settings made in the web UI (ACME accounts, DNS
providers and so on) are lost.

---

## Setup

1. **Edit `Deployment/settings/enterprise.settings.json`.** It is created from
   `enterprise.settings.example.json` the first time you run `Deploy.ps1` (it ships with every field
   present but empty) and is git-ignored, like the rest of your settings files — see
   [Deployment settings files](../../reference/configuration.md#deployment-settings-files).
   **Never put a secret in it** — put secrets in `main.parameters.json`.

2. **Create the app registration** that will front the web UI:

   ```powershell
   .\Deployment\Pre-install.ps1
   ```

   This creates the app registration with the five app roles from
   [`docs/setup/enterprise/app-roles.json`](app-roles.json) (`AutoCert.Reader`,
   `.CertificateContributor`, `.DistributionContributor`, `.EntraIDContributor`, `.Admin` — plus a
   sixth, disabled `.RevokeCertificate` entry, retired now that it's merged into
   `CertificateContributor`, kept only because Entra rejects deleting a role with existing
   assignments), sets `identifierUris` to `api://<appId>`, creates the app's service
   principal (required before any role can be assigned or admin consent granted), sets
   `appRoleAssignmentRequired = true` on it (so nobody can even sign in without one of the five
   roles assigned), assigns roles to any Entra Security Groups listed in
   [`Deployment/settings/securitygroups.settings.json`](../../../settings/templates/securitygroups.settings.example.json)
   (empty by default), and prints the tenant ID and application (client) ID to paste into step 3
   below. Safe to re-run — it updates the existing registration by display name rather than
   creating a duplicate. Pass `-FunctionAppHostname <hostname>` once the bot is deployed to also
   register Easy Auth's own callback redirect URI
   (`https://<hostname>/.auth/login/aad/callback`, registered under the **Web** platform, not
   Single-Page Application — Easy Auth redeems the authorization code server-side, so a
   SPA-platform redirect URI doesn't work here even though the web UI itself is a SPA; omit it on
   a first run, before you know the hostname, and re-run later).

   This script does **not** create Entra Security Groups, assign roles to individual users, or
   grant admin consent — those need a human decision (or a directory role) only your organisation
   can make. No separate web UI (`ClientApp`) sign-in configuration is needed: it uses Easy Auth's
   own session cookie, not MSAL/bearer tokens (see `Deployment/infrastructure/bot/modules/easy_auth.bicep`'s comment)
   — a 401 just redirects the browser to `/.auth/login/aad`. See the script's own `-?`/`Get-Help`
   output and the "Still to do" list it prints at the end.

   **Environments where you can't run this script yourself** (no Application Administrator role,
   or your organisation won't let this deployment create Entra Security Groups): hand the script
   (plus `app-roles.json`) to an Entra admin and have them run it, then send you back the printed
   tenant/client ID. If groups need creating too, that same admin creates them, fills their Object
   IDs into `securitygroups.settings.json`, and re-runs the script — it's idempotent, so re-running
   only ever adds what's missing.

   **Same script, same app registration shape, as the standard deployment path** — the only difference is which settings file (`enterprise.settings.json` here,
   `default.settings.json` for a standard deployment) ends up holding the resulting tenant/client
   ID. See [Web GUI RBAC](../../getting-started/azure-setup.md#web-gui-rbac)
   for the equivalent standard-mode walkthrough.

3. **Fill in the mandatory fields** in `enterprise.settings.json`:
   - `network.vnet.resourceGroup` / `.name`
   - `network.integrationSubnetName` / `network.privateEndpointSubnetName`
   - `privateDnsZones.resourceGroup` (only when `privateDnsZones.mode` is `existing`, the default)
     — the five zone names underneath it are pre-filled
   - `authentication.tenantId` / `.clientId` (from step 2)

   Everything else is optional and has an auto-create fallback if left empty — including the
   private DNS zones themselves (created and linked to the VNet if `privateDnsZones.resourceGroup`
   doesn't already have them) and `monitoring.logAnalyticsWorkspaceResourceId` (a new workspace is
   created if left empty; `monitoring.resourceGroup`/`.subscriptionId` say where). Leave everything
   else at its shipped default unless you have a specific reason to change it — see the
   [field reference](#what-each-field-controls) below.

4. **Check your settings are complete before deploying anything.** `Deploy.ps1 -Enterprise`
   validates the whole settings file first and calls no Azure API until validation passes, so
   simply running it is itself a safe check — an incomplete file fails fast with nothing
   deployed, reporting every problem in one pass rather than one per attempt:

   ```powershell
   .\Deployment\Deploy.ps1 -Enterprise
   ```

   ```
   Enterprise mode requires 3 setting(s) to be fixed in 'Deployment/settings/enterprise.settings.json' before deploying:

     - network.vnet.resourceGroup is required — the resource group holding the existing virtual network.
     - privateDnsZones.resourceGroup is required when privateDnsZones.mode is 'existing' — ...
     - authentication.clientId is required — ...

   Nothing has been deployed.
   ```

   There is no separate dry-run switch — once validation and pre-flight both pass, the script
   proceeds straight to deployment (see [Deploying](#deploying)). To preview the actual resource
   changes without applying them, run `az deployment sub what-if` yourself against
   `Deployment/infrastructure/main.bicep`, passing the same parameters file plus an `enterprise` parameter built from
   your settings file with `enabled: true` — which is exactly what `-Enterprise` does internally.

---

## What each field controls

Every field in `enterprise.settings.json` is validated by `Deploy.ps1` today, whether or not the
Bicep template already acts on it — validating early means a later step can start acting on a
field without a settings-file migration. **Live** fields change what gets deployed right now.
**Reserved** fields are accepted and checked for shape/consistency, but do not yet change
anything — they exist so the file is complete and stable across steps 20.1–20.9. If you're
wondering "what happens if I leave this empty", the **If empty / not set** column is the answer.

### `network`

| Field | Status | Required? | If empty / not set |
| --- | --- | --- | --- |
| `vnet.resourceGroup`, `vnet.name` | **Live** | **Required** | Deployment fails validation — never auto-created, always a reference to an existing VNet. Pre-flight also confirms both subnets actually exist |
| `vnet.subscriptionId` | **Live** | Optional | Defaults to the bot deployment's own subscription |
| `integrationSubnetName` | **Live** — Function App VNet integration | **Required** | Deployment fails validation. Pre-flight also confirms the `Microsoft.App/environments` delegation exists — it is never added for you |
| `privateEndpointSubnetName` | **Live** — hosts all five private endpoints | **Required** | Deployment fails validation. Pre-flight confirms it exists, unless `privateEndpointSubnetAddressPrefix` is set |
| `privateEndpointSubnetAddressPrefix` | **Live** — creates the private endpoint subnet | Optional | Empty — the subnet must already exist. Set (e.g. `10.0.1.0/27`, `/16`–`/28`) to create it when it is missing; ignored when the subnet exists, and with `-SkipEnterprisePreflight`. Needs Network Contributor on the VNet |
| `privateEndpointSubnetNsgName`, `privateEndpointSubnetRouteTableName` | **Live** — NSG and route table for a subnet the deployment creates | Optional | AutoCert's standard names, created in the VNet's resource group. An existing name there is attached unchanged. Ignored unless the subnet is created |
| `routeAllTrafficThroughVnet` | **Live** — sets `vnetRouteAllEnabled` | Optional (default `true`) | `true` — leave it, so outbound traffic is subject to your hub's route table. See [firewall-allowlist.md](firewall-allowlist.md) for what that route table needs to permit |

### `privateDnsZones`

| Field | Status | Required? | If empty / not set |
| --- | --- | --- | --- |
| `mode` | **Live** | Optional (default `"existing"`) | `"existing"` — each private endpoint gets a `privateDnsZoneGroup` referencing the zone below. Set `"policy"` to skip that and leave DNS registration to an Azure Policy DeployIfNotExists assignment instead |
| `resourceGroup` | **Live** | **Required when `mode` is `"existing"`** | Deployment fails validation. No auto-default to the bot's own resource group — this is meant to name a specific, deliberately-chosen location (usually the platform team's connectivity subscription), not wherever the bot happens to land |
| `sites`, `vault`, `blob`, `queue`, `table` (zone names) | **Live** | Optional | Pre-filled with the standard Azure public-cloud zone names (`privatelink.azurewebsites.net`, etc.) — only override for a sovereign cloud |
| `subscriptionId` | **Live** | Optional | Defaults to the bot deployment's own subscription |

Pre-flight (`Deploy.ps1 -Enterprise`) checks each of the five zones in `resourceGroup`: any that
already exist (and are already linked to `network.vnet`) are left completely untouched and simply
referenced, same as before. Any that are **missing** are created — and linked to the VNet — as
part of the same deployment, instead of failing. Creating a zone needs Private DNS Zone Contributor
(or Contributor) on `resourceGroup`; creating the VNet link additionally needs join permission on
the VNet itself (`Microsoft.Network/virtualNetworks/join/action` — part of Network Contributor, or
a narrower custom role) — ask the platform team for that scope on `network.vnet` if the deploying
identity doesn't already have it. In a fully-built Enterprise Scale landing zone the zones already
exist and are already linked, so none of this fires; it only matters while the landing zone is
still being stood up. `-SkipEnterprisePreflight` skips this check entirely, which also means
nothing gets auto-created (every zone is then treated as already there).

### `monitoring`

| Field | Status | Required? | If empty / not set |
| --- | --- | --- | --- |
| `logAnalyticsWorkspaceResourceId` | **Live** — target of every diagnostic setting and log-based alert query | Optional | **Auto-created.** Empty (the default) means this deployment creates its own new workspace — `resourceGroup`/`subscriptionId`/`createResourceGroup` below decide where. Fill it in instead to attach to an existing platform-owned workspace, exactly as Enterprise mode originally required |
| `resourceGroup` | **Live** | Optional, only consulted when `logAnalyticsWorkspaceResourceId` is empty | Empty (the default) means the new workspace lands in the bot's own resource group, same as a standard deployment. Fill it in to place it centrally instead (e.g. a hub/connectivity subscription) |
| `subscriptionId` | **Live** | Optional, only consulted when `logAnalyticsWorkspaceResourceId` is empty | Defaults to the bot deployment's own subscription |
| `createResourceGroup` | **Live** | Optional (default `true`), only consulted when `logAnalyticsWorkspaceResourceId` is empty | `true` — this deployment creates `resourceGroup` if it doesn't exist yet. Set `false` if the platform team vends the resource group instead |
| `diagnosticsRetentionDays` | Descriptive only, not wired into anything | Optional (default `365`) | `365`. `Microsoft.Insights/diagnosticSettings`' own `retentionPolicy` field only takes effect for a Storage/Event Hub destination — it's silently ignored for a Log Analytics workspace one, which is the only destination this deployment uses. Actual retention is the workspace's own setting, owned by the platform team |
| `actionGroupResourceId` | **Live** | Optional | If also `alertEmails` is empty: `Deploy.ps1` **warns** (not fails) that alert rules will have no receiver — proceeds anyway, since the webhook/service-desk/e-mail channels may already cover you |
| `alertEmails` | **Live** | Optional | **Auto-created** — a minimal action group (`modules/alerts.bicep`) is created from these addresses if `actionGroupResourceId` is empty |

When `logAnalyticsWorkspaceResourceId` is filled in, Enterprise mode behaves exactly as it
originally did: it never creates its own workspace, and `resourceGroup`/`subscriptionId`/
`createResourceGroup` above are ignored. When it's left empty, Enterprise mode uses the same
`createNew`/placement mechanism a standard deployment already offers
(`Deployment/infrastructure/main.bicep`'s `monitoring` + `placement` parameters) — just driven by this section's own
fields instead of `default.settings.json`'s `placement.logAnalytics`, so Enterprise mode's settings
stay self-contained in one file. A newly created Key Vault is placed exactly like a standard
deployment's, independently of this: via
`placement.keyVault` (independently of `placement.compute`/`placement.storage`) — see
[`docs/reference/configuration.md`](../../reference/configuration.md#deploysettingsdefaultsettingsjson)
and [Governance's hub-and-spoke note](governance.md#management-group-placement).

### `identity`

| Field | Status | Required? | If empty / not set |
| --- | --- | --- | --- |
| `userAssignedIdentityResourceId` | **Live** | Optional | **Auto-created.** Empty (the default, recommended) means the deployment creates and owns a user-assigned managed identity for the Function App. Set it to an existing identity's resource ID only if your organisation provisions identities centrally — that identity then needs every role `docs/setup/` lists for the bot; the deployment grants what it can automatically, the rest (Graph consent, Entra object ownership) is always manual regardless |

This is the one part of Enterprise mode that behaves differently from "reference something that
must already exist": everywhere else, Enterprise mode assumes the platform team owns the
resource and only ever references it. The identity is the exception, because a user-assigned
identity **has** to come into existence before the Function App that uses it, in the same
deployment — see the identity comment in `enterprise.settings.json`
for why.

### `authentication`

| Field | Status | Required? | If empty / not set |
| --- | --- | --- | --- |
| `tenantId`, `clientId` | **Live** | **Required** | Deployment fails validation. Never auto-created — the app registration must exist first (`Deployment/Pre-install.ps1`, see [Setup](#setup) step 2) |
| `allowedAudiences` | **Live** | Optional | Empty — the client ID and its `api://<clientId>` form are accepted automatically; only needed for an additional client sharing this API |
| `requireAppRoles` | **Live** — sets `AutoCert__RequireAppRoles`, which activates `Services/AppRoleService.cs`'s checks | Optional (default `true`) | `true` — leave it. `false` means any authenticated tenant user can operate the bot, which is authentication without authorization. `Deploy.ps1` warns if you set it `false` |

### `dataProtection`

| Field | Status | Required? | If empty / not set |
| --- | --- | --- | --- |
| `storageSku` | **Live** | Optional (default `"Standard_ZRS"`) | `Standard_ZRS`. **Migration hazard:** Azure cannot change storage redundancy in place — see [Migrating an existing deployment](#migrating-an-existing-deployment) |
| `keyVaultSku` | **Live** | Optional (default `"premium"`) | `premium` (HSM-backed keys available). Applies only to a vault this deployment creates — a bring-your-own vault referenced through `default.settings.json` is never modified. **Migration hazard:** Azure cannot change a vault's SKU in place either — same shape of problem as `storageSku`, see [Migrating an existing deployment](#migrating-an-existing-deployment) |
| `enablePurgeProtection` | **Live** | Optional (default `true`) | `true`. **Irreversible once applied** — `Deploy.ps1` refuses to proceed unless you also pass `-AcceptPurgeProtection`. Applies only to a vault this deployment creates |
| `softDeleteRetentionInDays` | **Live** (also drives the storage account's blob soft delete) | Optional (default `90`) | `90`. Key Vault soft delete applies only to a vault this deployment creates; blob soft delete applies to the storage account regardless |

---

## Deploying

```powershell
.\Deployment\Deploy.ps1 -Enterprise -AcceptPurgeProtection
```

Two flags worth knowing about:

- **`-AcceptPurgeProtection`** is required whenever
  `dataProtection.enablePurgeProtection` is `true` (the default). It's a deliberate,
  non-interactive acknowledgement that purge protection cannot be turned off once applied — the
  vault name becomes unusable until the soft-delete window expires, even if you delete the vault.
  Set the field to `false` instead if you don't want this.
- **`-Enterprise` combines with `-BuildFromSource`.** The local build is uploaded to the release
  storage account and deployed through ARM's "onedeploy", never Kudu, so it keeps working once
  inbound access is private-endpoint-only (step 20.3). See the troubleshooting entry below.

`Deploy.ps1 -Enterprise` runs, in order:

1. **Settings validation** — every mandatory field, all at once, before any Azure call.
2. **Pre-flight checks** — read-only `az` lookups: the integration subnet's delegation, both
   subnets' existence, the five private DNS zones (when `mode` is `existing`), the workspace, and
   — if this is a redeploy — whether the existing storage account's SKU matches
   `dataProtection.storageSku` (see the migration note below). Skip with
   `-SkipEnterprisePreflight` if the deploying identity can't read those resources; the
   deployment will then fail later and less clearly instead.
3. **Deployment** — via the release-package path (never `-BuildFromSource`, see above).

---

## Migrating an existing deployment

Turning on `-Enterprise` for a bot that's already deployed is not purely additive. Three things
change identity/state that Azure cannot migrate in place, or asks something of the network the
deployment cannot do for you:

### The bot's principal changes

Enterprise mode runs the Function App on a **user-assigned** managed identity instead of its
system-assigned one (see [`identity`](#identity) above). Redeploying with `-Enterprise`:

- **Does automatically:** create the new role assignments for the new identity, on everything
  the deployment already manages (Key Vault, release storage, and the bot's own
  storage account's data-plane roles).
- **Does not automatically:** remove the *old* system-assigned identity's role assignments — they
  are simply left behind; clean them up yourself once you've confirmed the new identity works.
- **Cannot do at all:**
  - Re-grant Microsoft Graph admin consent. The bot's Entra credential rotation
    (`Application.ReadWrite.OwnedBy` or the reader-app path — see `docs/setup/`) is consented
    to a specific service principal object; the new identity is a different object and needs its
    own consent.
  - Re-add the bot as **Owner** on every Entra object it rotates (App Registrations, Enterprise
    Applications, App Proxies). Ownership doesn't transfer between principals.

Plan for a maintenance window: deploy with `-Enterprise`, verify the new identity can reach Key
Vault and storage, re-consent Graph permissions, re-add ownership on managed objects, confirm a
renewal/rotation succeeds end-to-end, *then* remove the old identity's leftover role assignments.
A greenfield Enterprise deployment (nothing exists yet) is unaffected by any of this.

### Storage redundancy can't change in place

`dataProtection.storageSku` defaults to `Standard_ZRS`; an existing deployment's storage account
is `Standard_LRS`. Azure rejects an in-place SKU change between locally- and zone-redundant
outright — `Deploy.ps1`'s pre-flight check catches this before calling Azure and tells you which
of two things to do:

- Set `dataProtection.storageSku` to `Standard_LRS` to keep the account as it is (no migration,
  zone redundancy given up), or
- Migrate the storage account's redundancy first (see [Change how a storage account is
  replicated](https://learn.microsoft.com/azure/storage/common/redundancy-migration)), then
  deploy.

Zone redundancy is free of charge — no migration needed — only on a brand-new deployment.

### Key Vault SKU can't change in place either

Same shape of problem, one step later: `dataProtection.keyVaultSku` defaults to `"premium"`; an
existing deployment's vault (created before Enterprise mode existed) is `"standard"`. Azure does
not support changing a Key Vault's SKU in place at all — there is no supported migration path
Microsoft documents, only delete-and-recreate (which loses every certificate, secret and access
policy unless you back them up and restore them yourself). `Deploy.ps1`'s pre-flight check catches
the mismatch before calling Azure:

- Set `dataProtection.keyVaultSku` to `"standard"` to keep the vault as it is (no HSM-backed
  keys), or
- Accept that upgrading to `premium` on an existing vault means a real migration, not a redeploy.

This check — like all of `dataProtection`'s Key Vault settings — only applies to a vault this
deployment created. A bring-your-own vault referenced through `default.settings.json` is never
touched, regardless of what `dataProtection.keyVaultSku` says.

### The network must already be ready

Unlike the identity and storage/vault SKU migrations above, this one isn't really a migration
hazard so much as the same prerequisite every Enterprise deployment has (see
[Prerequisites](#prerequisites)) landing harder on a redeploy: if the integration subnet, private
endpoint subnet, or private DNS zones aren't in place and correctly configured yet,
`Deploy.ps1 -Enterprise`'s pre-flight check stops the deployment before it touches anything —
existing resources included. Nothing about a redeploy relaxes those requirements.

---

## Verifying

After a successful deploy:

```powershell
# Confirm the Function App is running on the user-assigned identity, not system-assigned
az functionapp identity show --name <function-app-name> --resource-group <rg>
# Expect: "type": "UserAssigned", with your identity's resource ID under userAssignedIdentities

# Confirm the storage account has no usable account keys
az storage account show --name <storage-account-name> --resource-group <rg> --query allowSharedKeyAccess
# Expect: false

# Confirm the storage SKU matches what you asked for
az storage account show --name <storage-account-name> --resource-group <rg> --query sku.name

# Confirm the Function App has no public inbound access and is VNet-integrated
az functionapp show --name <function-app-name> --resource-group <rg> --query "{public:publicNetworkAccess, subnet:virtualNetworkSubnetId, routeAll:vnetRouteAllEnabled}"
# Expect: public = Disabled, subnet = your integration subnet's resource ID, routeAll = true

# Confirm all five private endpoints exist and are Approved
az network private-endpoint list --resource-group <rg> --query "[].{name:name, state:privateLinkServiceConnections[0].privateLinkServiceConnectionState.status}" -o table
# Expect: 5 rows (pep-<function-app>, pep-<key-vault>, pep-<storage>-blob/-queue/-table), all Approved

# Confirm the Key Vault has no public inbound access
az keyvault show --name <key-vault-name> --query "properties.{public:publicNetworkAccess, purgeProtection:enablePurgeProtection, softDelete:softDeleteRetentionInDays}"
# Expect: public = Disabled, purgeProtection matches dataProtection.enablePurgeProtection, softDelete matches dataProtection.softDeleteRetentionInDays

# From a machine that's actually on the VNet (or peered/VPN'd into it) — confirm the private
# hostnames resolve to private IPs, not the public ones
nslookup <function-app-name>.azurewebsites.net
nslookup <key-vault-name>.vault.azure.net
# Expect: an address inside your VNet's / private endpoint subnet's range, not a public Azure IP

# Confirm Easy Auth is configured and enforcing authentication. `az webapp auth show`'s own
# --query does NOT reliably reflect authsettingsV2 (it flattens to a V1 shape and silently returns
# null for V2-only paths like globalValidation.* — confirmed live, 2026-09-08) — query the raw
# resource instead:
az rest --method GET --uri "https://management.azure.com/subscriptions/<subscription-id>/resourceGroups/<rg>/providers/Microsoft.Web/sites/<function-app-name>/config/authsettingsV2?api-version=2023-01-01" --query "properties.{platformEnabled:platform.enabled, requireAuth:globalValidation.requireAuthentication, unauthAction:globalValidation.unauthenticatedClientAction, aadEnabled:identityProviders.azureActiveDirectory.enabled, tokenStore:login.tokenStore.enabled}"
# Expect: platformEnabled = true, requireAuth = true, unauthAction = AllowAnonymous, aadEnabled =
# true, tokenStore = true (this is what persists the browser session after
# sign-in; the web UI has no MSAL/bearer-token flow of its own to fall back on).
#
# unauthAction MUST be AllowAnonymous, not Return401: requireAuthentication applies at the
# PLATFORM level, in front of every route including the anonymous catch-all that serves the SPA
# shell itself, with no way to exclude just that route — Return401 blocks the very first
# unauthenticated `GET /` before the SPA's own JS (which is what notices a 401 from an API call
# and redirects to sign-in) ever loads, leaving the browser stuck on a bare platform 401 page. See
# Deployment/infrastructure/bot/modules/easy_auth.bicep's comment.

# The SPA shell itself must load unauthenticated — this is the exact regression the AllowAnonymous
# setting above exists to prevent
curl -i https://<function-app-name>.azurewebsites.net/
# Expect: HTTP/1.1 200

# An unauthenticated API call must still be rejected — now from the app's own code
# (Functions/Http/*.cs each check User.Identity?.IsAuthenticated first), not from Easy Auth itself
curl -i https://<function-app-name>.azurewebsites.net/api/certificates
# Expect: HTTP/1.1 401 (no session cookie/Authorization header was sent)

# A request with a valid bearer token for the app registration, but from a user with none of the
# 6 app roles assigned, must be rejected too — Easy Auth only proves identity, not authorization
curl -i -H "Authorization: Bearer <token>" https://<function-app-name>.azurewebsites.net/api/certificates
# Expect: HTTP/1.1 403, from AppRoleService.cs's own check — not from Easy Auth itself

# Confirm AutoCert__RequireAppRoles reached the app
az functionapp config appsettings list --name <function-app-name> --resource-group <rg> --query "[?name=='AutoCert__RequireAppRoles'].value" -o tsv
# Expect: True
```

### Event Grid bridge

Only relevant when `enableEventGridBridge` is `true`. Enterprise mode's version delivers to a
Storage Queue rather than the standard path's public webhook — see
`modules/eventgrid_queue_bridge.bicep`'s comments.

```powershell
# Confirm the system topic has a system-assigned identity and the queue subscription uses it
az eventgrid system-topic event-subscription show --name sub-autocert-secret-new-version --system-topic-name egst-<key-vault-name> --resource-group <key-vault-rg> --query "{destination:destination.endpointType, identity:deliveryWithResourceIdentity.identity.type}"
# Expect: destination = StorageQueue, identity = SystemAssigned

# Confirm the identity actually has Storage Queue Data Message Sender on the storage account
az role assignment list --assignee <system-topic-principal-id> --scope <storage-account-resource-id> --query "[].roleDefinitionName" -o tsv
# Expect: Storage Queue Data Message Sender

# Trigger a real event (import any certificate version into the Key Vault, or wait for a renewal),
# then confirm KeyVaultSecretNewVersionQueueHandler picked it up
az monitor app-insights query --app <app-insights-name> --resource-group <rg> --analytics-query "traces | where message has 'Distribution orchestration scheduled from Event Grid' | order by timestamp desc | take 5"
```

A real signed-in user gets their session the ordinary way: open the web UI in a browser, the SPA
shell loads immediately (unauthenticated — `AllowAnonymous` at the platform level), its first API
call gets a `401` from the app's own code, and `client.ts`'s bootstrap redirects
the browser to `/.auth/login/aad`; Easy Auth's own session cookie then authenticates every
subsequent fetch call — no separate MSAL configuration needed. For scripted/curl-based testing of
the 403 check above without a browser, `az account get-access-token --resource api://<client-id>`
(from an account that already has an app role assigned) still gets you a bearer token Easy Auth's
AAD validation config (`allowedAudiences`) accepts directly in an `Authorization` header, exactly
like the curl example does.

### Diagnostics and alerts

```powershell
# Confirm all six diagnostic settings exist (Function App, App Service Plan, Key Vault, and the
# storage account's blob/queue/table sub-services), all pointing at the platform workspace
az monitor diagnostic-settings show --name diag-platform-workspace --resource <function-app-resource-id> --query workspaceId
az monitor diagnostic-settings show --name diag-platform-workspace --resource <key-vault-resource-id> --query "{workspace:workspaceId, logs:logs[0].categoryGroup}"
# Expect: workspace = your enterprise.monitoring.logAnalyticsWorkspaceResourceId, logs[0].categoryGroup = allLogs

# Confirm the four alert rules exist and are enabled
az resource list --resource-group <rg> --resource-type Microsoft.Insights/scheduledQueryRules --query "[].{name:name, enabled:properties.enabled, severity:properties.severity}" -o table
az resource list --resource-group <rg> --resource-type Microsoft.Insights/metricAlerts --query "[].{name:name, enabled:properties.enabled}" -o table
# Expect: alert-autocert-renewal-failure, -distribution-failure, -certificate-near-expiry (scheduledQueryRules), alert-autocert-http-5xx (metricAlerts)

# If alertEmails was set (and actionGroupResourceId wasn't): confirm the action group was created
# and every alert rule actually references it
az monitor action-group show --name ag-autocert --resource-group <rg> --query "emailReceivers[].emailAddress"
```

Forcing a real firing end-to-end (Application Insights ingestion + a scheduled query rule's own
evaluation cadence can take several minutes even after the underlying log line lands) has not been
done in this session — a log line matching each query is written by the code paths described in
`modules/alerts.bicep`'s own comments, but a live 15-minute evaluation cycle actually catching one
and reaching a real action group's e-mail address is unconfirmed.

---

## Troubleshooting

**"Enterprise mode requires N setting(s) to be fixed"** — the settings file is incomplete.
The message lists every missing or invalid field in one run; fix them all before retrying rather
than one at a time.

**"Integration subnet ... is not delegated to 'Microsoft.App/environments'"** — the pre-flight
check found the subnet but it lacks the delegation Flex Consumption requires. Fix:

```powershell
az network vnet subnet update --resource-group <vnet-rg> --vnet-name <vnet-name> --name <subnet-name> --delegations Microsoft.App/environments
```

**"Private endpoint subnet ... not found"** / **"Integration subnet ... not found"** — the
pre-flight check couldn't find the named subnet in the named VNet. Check the names and resource
group in `enterprise.settings.json` against what actually exists, or ask whoever owns the VNet to
create it. For the private endpoint subnet only, you can instead set
`network.privateEndpointSubnetAddressPrefix` and let the deployment create it (see
[Networking](#networking)).

**"Storage account ... is 'Standard_LRS', but dataProtection.storageSku asks for
'Standard_ZRS'"** — see [Storage redundancy can't change in place](#storage-redundancy-cant-change-in-place)
above.

**"Key Vault ... is 'standard', but dataProtection.keyVaultSku asks for 'premium'"** (or the
reverse) — see [Key Vault SKU can't change in place either](#key-vault-sku-cant-change-in-place-either)
above.

**"Private DNS zone(s) to be created in ..." / "... to be linked to VNet ..."** — informational,
not an error: pre-flight found one or more of the five zones (or their VNet link) missing in
`privateDnsZones.resourceGroup` and this deployment is about to create them. If that's not what
you expected — e.g. the platform team says the zones already exist — double-check
`privateDnsZones.resourceGroup`/`subscriptionId` and the five zone names against what actually
exists; a deployment that then fails partway through creating a zone/link usually means the
deploying identity lacks Private DNS Zone Contributor on `resourceGroup`, or join permission
(`Microsoft.Network/virtualNetworks/join/action`) on `network.vnet` for the link. Set
`privateDnsZones.mode` to `"policy"` instead if an Azure Policy assignment handles DNS registration
for you.

**"dataProtection.enablePurgeProtection is true, which is IRREVERSIBLE"** — re-run with
`-AcceptPurgeProtection`, or set the field to `false` if you don't want purge protection.

**`-Enterprise -BuildFromSource` together** — no longer blocked (step 20.9): the local build is
uploaded to the release storage account under a fixed `autocert-buildfromsource.zip` blob
name (overwritten on every run — never a real published release) and deployed the same
appPackageUri/"onedeploy" way a real release is — the same path every `-BuildFromSource` run takes
now, so nothing depends on Kudu, which is unreachable once inbound access is private-only. Needs
write access to the release storage account (`Deployment/settings/release.settings.json`):
Storage Blob Data Contributor for your own identity, or permission to list the account's keys.

**Event Grid bridge (`enableEventGridBridge: true`) and Enterprise mode together** — no longer
blocked (step 20.5): with `-Enterprise`, setting `enableEventGridBridge` to `true` provisions a
Storage-Queue-based bridge (`modules/eventgrid_queue_bridge.bicep`) instead of the public webhook
`modules/event_grid_subscription.bicep` uses on the standard path — see
[Event Grid bridge](#event-grid-bridge) under Verifying. The bot's own scheduled renewals never
depended on either bridge; only distribution for certificates changed *outside* the bot's own
renewal flow (manual Key Vault imports, other tooling) does.

**Deployment succeeds but the web UI / API is unreachable** — expected once network isolation is
on: the Function App only accepts inbound traffic from its private endpoint now. Reach it from a
machine on the VNet, a peered VNet, or over VPN/ExpressRoute — not from the open internet. See
[Verifying](#verifying) for how to confirm the private endpoint is actually resolving.

**"Found N app registrations named '...' — ambiguous"** (from
`Pre-install.ps1`) — more than one app registration already shares that exact
display name. Entra ID does not enforce display name uniqueness, so this can happen if the script
(or someone by hand) created one previously under a slightly different flow. Rename or delete the
extras in the Entra admin center, then re-run the script.

**Every request gets 401, even with what looks like a valid bearer token** — check the token's
`aud` (audience) claim matches one of `authentication.clientId`, `api://<clientId>`, or an entry
in `authentication.allowedAudiences`; a token acquired for a different resource/scope will not
validate. Also confirm the token's issuer matches `easy_auth.bicep`'s `openIdIssuer` — a v1.0
token from an app configured to accept only v2.0 tokens (or vice versa) fails validation with a
similarly generic 401.

**Sign-in fails asking for a client secret, or Easy Auth reports a missing
`MICROSOFT_PROVIDER_AUTHENTICATION_SECRET` app setting** — this deployment deliberately does not
configure one (see `easy_auth.bicep`'s comment on `registration.clientSecretSettingName`): with no
secret configured, Easy Auth performs its own `/.auth/login/aad` authorization-code exchange using
PKCE (treating the app registration as a public client), the same way a plain SPA would, rather
than needing a confidential-client secret. If you hit this in practice, it means this assumption
doesn't hold for your tenant/configuration — please report it, since it has not been confirmed
against a live deployment of either mode.

**A user has been assigned an app role but still gets 403** — app role assignments and Easy Auth
sign-in are independent: being assigned a role does not by itself let someone sign in if
`globalValidation.defaultAuthorizationPolicy` or Conditional Access restricts who may authenticate
at all. Also confirm the role was assigned on the **service principal** (Enterprise applications →
this app → Users and groups), not just visible on the application object — role assignment always
targets the service principal, which is why `Pre-install.ps1` creates one.

**Event Grid queue bridge is provisioned but nothing is ever distributed** —
`KeyVaultSecretNewVersionQueueHandler.ParseQueueMessage` handles both plain JSON and
base64-encoded queue message text, because whether Event Grid's Storage Queue destination writes
one or the other has not been confirmed against a live delivery (see the method's own comment).
If both parse attempts are failing, check Application Insights for `"Event Grid queue message
failed to parse"` warnings and compare the logged message length against what actually landed in
the queue (`az storage message peek --queue-name kv-secret-new-version-events --account-name
<storage-account-name> --auth-mode login`) — please report the actual wire format if you hit this,
since it would mean the fallback needs a third case.

**The "certificate nearing expiry" alert never fires, even close to actual expiry** — it's fed by
Key Vault's own `Microsoft.KeyVault.CertificateNearExpiry` Event Grid event, whose threshold Key
Vault decides internally and is **not** the same as `AutoCert__RenewBeforeExpiry` (a
percentage of the certificate's lifetime, not a fixed day count) — see
`KeyVaultSecretNewVersionQueueHandler.cs`'s `LogCertificateNearExpiry` comment. Treat this alert as
a best-effort last-resort backstop, not a precise mirror of the app's own renewal-window logic; the
renewal-failure alert above is the more actionable one for "why hasn't this renewed yet".

For everything else (RBAC grants, DNS provider setup, distribution target permissions), see the
standard [Access Control & Permissions](../README.md) reference — it
applies unchanged to an Enterprise deployment.

---

## See also

- [firewall-allowlist.md](firewall-allowlist.md) — what your hub firewall / NSG needs to allow once `routeAllTrafficThroughVnet` routes outbound traffic through it
- [app-roles.json](app-roles.json) — the 6 app roles manifest, source of truth for both `Pre-install.ps1` and `Services/AppRoleService.cs`
- [`Deployment/settings/securitygroups.settings.json`](../../../settings/templates/securitygroups.settings.example.json) — Entra Security Groups to assign the five app roles to; `Pre-install.ps1` applies this list, since this deployment cannot create the groups themselves
- [`Deployment/Pre-install.ps1`](../../../Pre-install.ps1) — creates/updates the Entra ID app registration Easy Auth validates tokens against
- [`Deployment/settings/enterprise.settings.json`](../../../settings/templates/enterprise.settings.example.json) — the settings file itself, with inline `_comment` fields covering the same ground as this page
- [`Deployment/infrastructure/bot/modules/eventgrid_queue_bridge.bicep`](../../../infrastructure/bot/modules/eventgrid_queue_bridge.bicep) / [`eventgrid_queue_rbac.bicep`](../../../infrastructure/bot/modules/eventgrid_queue_rbac.bicep) — the private-endpoint-compatible Event Grid bridge (`enableEventGridBridge: true` + `-Enterprise`)
- [`Deployment/infrastructure/bot/modules/diagnostic_settings.bicep`](../../../infrastructure/bot/modules/diagnostic_settings.bicep) — the six diagnostic settings (Function App, App Service Plan, Key Vault, storage blob/queue/table)
- [`Deployment/infrastructure/bot/modules/alerts.bicep`](../../../infrastructure/bot/modules/alerts.bicep) — the action group and the four alert rules
- [disaster-recovery.md](disaster-recovery.md) — RTO/RPO by component, the redeploy runbook, and the registry table backup/restore procedure
- [governance.md](governance.md) — management-group placement, policy compliance, WAF pillar mapping, and the `what-if` + PSRule verification gate (with real findings from running it)
- [Access Control & Permissions](../README.md) — RBAC reference (applies to both deployment modes)
- [Deployment & Setup](../../getting-started/deployment-setup.md) — the standard (non-Enterprise) deployment guide
