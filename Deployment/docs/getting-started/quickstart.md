# Quick Start

The shortest path to a running bot and a first certificate, using a published release.

## Before you start

You need (see [Requirements](requirements.md#before-your-first-deployment) for details):

- an Azure subscription where you are **Owner**, or Contributor plus Role Based Access Control
  Administrator — the deployment grants the bot access to what it manages,
- the Azure CLI and PowerShell 7,
- a DNS zone for your domain in Azure DNS or one of the [supported DNS providers](../setup/dns-zones/README.md).

## The fastest way: the Azure portal

[![Deploy to Azure](https://aka.ms/deploytoazurebutton)](https://portal.azure.com/#create/Microsoft.Template/uri/https%3A%2F%2Fraw.githubusercontent.com%2Fmalmesater%2FAzure-Certificate-Automation%2Fmain%2FDeployment%2Finfrastructure%2Fportal.json/uiFormDefinitionUri/https%3A%2F%2Fraw.githubusercontent.com%2Fmalmesater%2FAzure-Certificate-Automation%2Fmain%2FDeployment%2Finfrastructure%2FuiFormDefinition.json)

Choose a subscription, a region and a short prefix for the resource names, and the latest release is
deployed — no tools needed. Then continue at [step 4](#4-turn-on-sign-in).

For a landing zone with your own virtual network and private endpoints, use the Enterprise button
instead. Run `Deployment/Pre-install.ps1` before it, and follow
[Deploy to Azure from GitHub](../setup/enterprise/README.md#deploy-to-azure-from-github):

[![Deploy to Azure (Enterprise)](https://aka.ms/deploytoazurebutton)](https://portal.azure.com/#create/Microsoft.Template/uri/https%3A%2F%2Fraw.githubusercontent.com%2Fmalmesater%2FAzure-Certificate-Automation%2Fmain%2FDeployment%2Finfrastructure%2Fportal.json/uiFormDefinitionUri/https%3A%2F%2Fraw.githubusercontent.com%2Fmalmesater%2FAzure-Certificate-Automation%2Fmain%2FDeployment%2Finfrastructure%2FuiFormDefinition.enterprise.json)

To grant AutoCert access to your DNS zones and target resources later, use the scripts below; for
a deployment made from the portal, run `.\Deployment\Upgrade.ps1 -ResourceGroup <rg> -FunctionAppName <name>`
once first, so the scripts know about it.

## 1. Get the code and sign in

```powershell
git clone https://github.com/malmesater/Azure-Certificate-Automation.git
cd Azure-Certificate-Automation
az login
```

## 2. Create your settings

```powershell
.\Deployment\Deploy.ps1
```

The first run copies the settings templates into `Deployment/settings/` and stops. These are your
own files — git ignores them. Fill in:

| File | What to set |
| --- | --- |
| `naming.settings.json` | `customerPrefix` (e.g. your organisation's short name), `regionCode` and `environment` — every resource name is built from them, see [Naming](../reference/naming.md) |
| `default.settings.json` | `subscriptionId` — where the bot is deployed |
| `main.parameters.json` | `location` — the Azure region — and the tags you want |

Everything else can stay at its default for now. `release.settings.json` already points at this
repository's GitHub Releases, so there is nothing to build.

## 3. Deploy

```powershell
.\Deployment\Deploy.ps1 -WhatIf   # optional: preview what will be created
.\Deployment\Deploy.ps1
```

One ARM deployment creates the resource group, the Function App with the latest release, a Key
Vault, a storage account, Application Insights and every role assignment the bot needs. It prints
the Function App's name when it is done.

## 4. Turn on sign-in

A new deployment has **no authentication** until you configure it, so do this before anything else:
follow [Azure portal setup — Web GUI RBAC](azure-setup.md#web-gui-rbac).

## 5. Configure and issue a certificate

Open `https://<function-app-name>.azurewebsites.net/` and sign in.

1. **Setup** — pick your DNS provider and enter its credentials, choose the ACME CA (Let's Encrypt
   by default) and your contact e-mail, and save. For Azure DNS, the zone must also be listed in
   `default.settings.json`'s `dnsZones` so the bot is granted access — see
   [Azure DNS](../setup/dns-zones/azure-dns.md).
2. **Certificates → Add certificate** — enter the DNS names (e.g. `example.com`,
   `*.example.com`) and issue it.

The bot creates the ACME account, proves control of the domain with a DNS TXT record, and stores
the certificate in Key Vault. It is renewed automatically before it expires.

## Next steps

- **Push the certificate to where it is used** — App Service, Front Door, Application Gateway,
  API Management, Container Apps, AKS, VMs and Arc machines: see [Setup guides](../setup/README.md).
- **Get notified** of renewals and failures by Slack, Teams, e-mail or a service desk ticket:
  see [Notifications](../features/notifications/README.md).
- **Rotate Entra ID credentials**: see [Entra ID credential rotation](../setup/entra-id/README.md).
- **Keep it up to date**: `.\Deployment\Update.ps1` moves to the newest release without touching
  your settings — see [Deployment & Setup](deployment-setup.md#updating-and-changing-a-deployment).

## If something goes wrong

| Problem | What to do |
| --- | --- |
| `Deploy.ps1` stops after creating the settings files | Expected on the first run — fill them in and run it again |
| "No subscriptions found" | `az login` first |
| `AuthorizationFailed` on a role assignment | You need Owner, or Contributor plus Role Based Access Control Administrator |
| The web UI answers "Unauthorized" | See [Web GUI RBAC](azure-setup.md#web-gui-rbac) |
| Issuing a certificate fails | Check the DNS provider credentials on **Setup**, then [Troubleshooting](../troubleshooting/README.md) |

More in [Deployment & Setup](deployment-setup.md) and [Troubleshooting](../troubleshooting/README.md).
