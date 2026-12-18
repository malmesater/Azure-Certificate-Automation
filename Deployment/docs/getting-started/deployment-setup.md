# Deployment & Setup Guide

Every way to deploy Azure Certificate Automation, in detail. For the shortest path, see the
[Quick start](quickstart.md) instead.

## Contents

1. [Requirements](#requirements)
2. [The settings files](#the-settings-files)
3. [Deploying with Deploy.ps1](#deploying-with-deployps1)
4. [After the first deployment](#after-the-first-deployment)
5. [Updating and changing a deployment](#updating-and-changing-a-deployment)
6. [Building from source](#building-from-source)
7. [Deploying from a pipeline](#deploying-from-a-pipeline)
8. [Deploying without the scripts](#deploying-without-the-scripts)
9. [Multi-subscription setup](#multi-subscription-setup)
10. [Troubleshooting](#troubleshooting)

---

## Requirements

See **[Requirements — Before your first deployment](requirements.md#before-your-first-deployment)**:
the Azure permissions you need (the deployment creates role assignments, so Contributor alone is
not enough), the Azure CLI and PowerShell 7, and `az login`.

---

## The settings files

Everything a deployment needs comes from `Deployment/settings/`. The tracked templates live in
`Deployment/settings/templates/`; the first `Deploy.ps1` run copies each one to its working name
(without `.example`) and stops so you can fill them in. The working copies are ignored by git, so
your subscription ids and resource names never end up in a commit, and pulling a new version never
overwrites them.

| File | What it holds |
| --- | --- |
| `naming.settings.json` | How every resource name is built: prefix, region code, environment, … — see [Naming](../reference/naming.md) |
| `default.settings.json` | The subscription to deploy to, Key Vault and monitoring choices, DNS zones and other existing resources the bot may use, placement, hosting plan |
| `release.settings.json` | Where packages come from: `github` (GitHub Releases, the default in the public repository) or `storage` (a release storage account of your own) |
| `main.parameters.json` | Region, resource group behaviour and tags — the parameters `main.bicep` is deployed with |
| `resources/*.settings.json` | One file per distribution target type: the App Services, gateways, VMs, … the bot is granted access to |
| `enterprise.settings.json` | Only for `Deploy.ps1 -Enterprise` |
| `securitygroups.settings.json` | Entra security groups to assign the web UI's app roles to (`Pre-install.ps1`) |

Every field is explained by the `_comment` next to it, and in
[Configuration — Deployment settings files](../reference/configuration.md#deployment-settings-files).

---

## Deploying with Deploy.ps1

```powershell
.\Deployment\Deploy.ps1
```

1. **First run:** creates the settings files listed above and stops. Fill in at least
   `naming.settings.json` and the `subscriptionId` in `default.settings.json`.
2. **Second run:** checks the settings files and the resources they name, resolves the release
   package, and deploys `Deployment/infrastructure/main.bicep` — resource groups, Function App,
   Key Vault, storage, monitoring, every role assignment — and the application code, in one ARM
   deployment.

Useful parameters (`Get-Help .\Deployment\Deploy.ps1 -Detailed` lists them all):

```powershell
# Preview what would change, deploy nothing
.\Deployment\Deploy.ps1 -WhatIf

# Deploy a specific release instead of the latest
.\Deployment\Deploy.ps1 -Version 1.2.1

# Enterprise topology: VNet integration, private endpoints, Easy Auth
.\Deployment\Deploy.ps1 -Enterprise -AcceptPurgeProtection
```

The deployment region comes from `main.parameters.json`'s `location`.

---

## After the first deployment

1. **Turn on sign-in for the web UI** — a standard deployment has no authentication until you do.
   See [Web GUI RBAC](azure-setup.md#web-gui-rbac).
2. Open `https://<function-app-name>.azurewebsites.net/`.
3. On the **Setup** page, pick your DNS provider and ACME CA and save.
4. On the **Certificates** page, issue your first certificate.
5. Fill in `default.settings.json`'s `bot` section (resource group and Function App name), so the
   other scripts find the deployment without parameters. `Upgrade.ps1` does this for you.

---

## Updating and changing a deployment

| You want to | Run |
| --- | --- |
| Move to a newer release | `.\Deployment\Update.ps1` |
| Pin or roll back a version | `.\Deployment\Update.ps1 -Version 1.2.1` |
| Grant access to a new resource, or pick up infrastructure changes | `.\Deployment\Upgrade.ps1`, then `.\Deployment\Deploy.ps1` |

`Update.ps1` only replaces the code, so settings made in the web UI are untouched.

`Deploy.ps1` redeclares the Function App's whole app-settings list, so anything configured in the
web UI since the last run — ACME, DNS providers, notification targets — must be captured first.
`Upgrade.ps1` copies those settings into `main.parameters.json`'s `botAdditionalAppSettings`, and
records resources the bot was granted access to outside the settings files. `Deploy.ps1` refuses to
run when it would delete or roll back a web UI setting; `-SkipAppSettingsCheck` overrides that.

See [Deployment & releases](../features/deployment-releases/README.md) for release sources,
channels and the checks made before every deployment.

### Updating from the Azure portal

When a newer release is published on GitHub, the web UI's footer shows "Version X is available"
to everyone who signs in, with a link to the release notes. An installation made with a
**Deploy to Azure** button (standard or Enterprise) is updated with this button:

[![Update from GitHub](https://aka.ms/deploytoazurebutton)](https://portal.azure.com/#create/Microsoft.Template/uri/https%3A%2F%2Fraw.githubusercontent.com%2Fmalmesater%2FAzure-Certificate-Automation%2Fmain%2FDeployment%2Finfrastructure%2Fupdate%2Fportal-update.json/uiFormDefinitionUri/https%3A%2F%2Fraw.githubusercontent.com%2Fmalmesater%2FAzure-Certificate-Automation%2Fmain%2FDeployment%2Finfrastructure%2FuiFormDefinition.update.json)

Choose the subscription and resource group AutoCert is installed in, then its Function App. Leave
**Version** empty for the latest release, or enter one (for example `1.4.0`) to install or roll back
to that release. Like `Update.ps1`, it only replaces the code
([`update/portal-update.bicep`](../../infrastructure/update/portal-update.bicep)), so settings
made in the web UI are kept.

**Do not update by running an installation button again.** A Deploy to Azure installation
redeclares the Function App's app settings, so everything configured in the web UI since — ACME
accounts, DNS providers, notifications — would be lost.

An update only replaces the code. When a release also changes the infrastructure (its CHANGELOG
entry says so), use `Upgrade.ps1` and `Deploy.ps1` as in the table above.

For an Enterprise installation the package comes from GitHub, so your firewall must allow the
download hosts in the [firewall allowlist](../setup/enterprise/firewall-allowlist.md#release-checks).

---

## Building from source

```powershell
.\Deployment\Deploy.ps1 -BuildFromSource
```

Builds the web UI and the app from your working tree (requires the .NET 10 SDK and Node.js 22),
runs the tests, uploads the package to your release storage account and deploys it from there.
It needs a release storage account even when `release.source` is `github`: set
`release.settings.json`'s `resourceGroup` and `storageAccountName`, and run
`.\Development\Release.ps1 -Version <x.y.z>` once to create it. Your identity needs
Storage Blob Data Contributor on it (or permission to list its keys).

To publish your own builds for every environment, set `release.source` to `storage` and publish
with `Development/Release.ps1`; `Deploy.ps1` and `Update.ps1` then deploy from there.

---

## Deploying from a pipeline

`Deploy.ps1` and `Update.ps1` run unattended once the settings files exist. Keep the settings files
in a private repository or a secure pipeline variable, and sign in with a service principal or
workload identity that has the permissions from [Requirements](requirements.md#before-your-first-deployment).

```yaml
# GitHub Actions
name: Deploy AutoCert
on: workflow_dispatch

permissions:
  id-token: write
  contents: read

jobs:
  deploy:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4

      - uses: azure/login@v2
        with:
          client-id: ${{ secrets.AZURE_CLIENT_ID }}
          tenant-id: ${{ secrets.AZURE_TENANT_ID }}
          subscription-id: ${{ secrets.AZURE_SUBSCRIPTION_ID }}

      # Restore Deployment/settings/*.json from wherever you keep them here.

      - name: Update to the latest release
        shell: pwsh
        run: ./Deployment/Update.ps1
```

---

## Deploying without the scripts

The **Deploy to Azure** button in the [README](../../../README.md#quick-start) deploys
`Deployment/infrastructure/portal.json` from the portal — a thin wrapper around `main.json` with
only the parameters the portal can handle — with a form
(`Deployment/infrastructure/uiFormDefinition.json`) that asks for the region and the naming prefix,
region code (automatic from the region, or your own), instance (01–10) and environment (p, t, d or
your own), passed as `namingOverrides`, and deploys the latest GitHub Release. See
[Naming](../reference/naming.md) for how these build the resource names.

The **Deploy to Azure (Enterprise)** button uses the same `portal.json` with its own form
(`Deployment/infrastructure/uiFormDefinition.enterprise.json`), which also asks for the virtual
network, subnets, private DNS zones, monitoring, the app registration from `Pre-install.ps1` and the
data-protection choices, and passes them as the `enterprise` parameter. See
[Deploy to Azure from GitHub](../setup/enterprise/README.md#deploy-to-azure-from-github).

The scripts are a convenience around plain ARM deployments. To deploy the infrastructure yourself:

```powershell
az deployment sub create `
  --location swedencentral `
  --template-file Deployment/infrastructure/main.bicep `
  --parameters @Deployment/settings/main.parameters.json `
  --parameters appPackageUri=<package URL>
```

`appPackageUri` is a URL Azure can download the package from without signing in — a GitHub
Release asset of the public repository, or a SAS URL to your own storage. Leave it out to deploy
the infrastructure only. The Bicep templates read the settings files at compile time, so they must
exist in `Deployment/settings/` first.

`Deploy.ps1` additionally grants the Azure App Service and Azure Front Door service principals
read access to Key Vault, and makes the bot an owner of the Entra ID applications it rotates — see
its help for those steps if you deploy without it.

---

## Multi-subscription setup

The bot can live in one subscription and manage resources in others: every entry in the settings
files takes an optional `subscriptionId`.

```json
// default.settings.json
{
  "subscriptionId": "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx",
  "dnsZones": [
    { "resourceGroup": "rg-dns", "name": "example.com", "subscriptionId": "yyyyyyyy-yyyy-yyyy-yyyy-yyyyyyyyyyyy" }
  ]
}
```

With `release.source` `storage`, `release.settings.json`'s `subscriptionId` lets one release storage
account serve deployments in several subscriptions. Compute, storage, Key Vault and Log Analytics
can each be placed in a resource group or subscription of their own with `default.settings.json`'s
`placement` block — see [Configuration](../reference/configuration.md).

---

## Troubleshooting

| Problem | What to do |
| --- | --- |
| "No subscriptions found" / authentication failed | `az login`, then `az account show` to check the subscription |
| "Insufficient privileges" / `AuthorizationFailed` on a role assignment | You need Owner, or Contributor plus Role Based Access Control Administrator — see [Requirements](requirements.md#before-your-first-deployment) |
| "This deployment would change settings configured from … web UI" | Run `.\Deployment\Upgrade.ps1` first, then deploy again |
| "No GitHub release 'latest' found" | Check `release.settings.json`'s `gitHubRepository` |
| "Release storage account … firewall" | See the fix in the message: allow the Function App as a resource instance, or allow public access |
| `PackageUriDownloadException` during deployment | Azure could not download the package — check the release storage firewall, or that the release exists |
| Web UI shows 401/403 | See [Web GUI RBAC](azure-setup.md#web-gui-rbac) |

More in [Troubleshooting](../troubleshooting/README.md).

---

## Next steps

1. [Configure sign-in and app roles](azure-setup.md)
2. [Set up your DNS provider](../setup/dns-zones/README.md)
3. [Add distribution targets](../setup/README.md)
