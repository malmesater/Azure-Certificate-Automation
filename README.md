# Azure Certificate Automation

End-to-end TLS certificate lifecycle management for Azure and Azure Arc.

AutoCert issues and renews ACME certificates (Let's Encrypt by default; any ACME v2 CA works) via
DNS-01 and stores them in Azure Key Vault. It then pushes each renewed certificate to the Azure
services and servers that use it, with no operator involved. It also rotates the client secrets
and certificates of Entra ID App Registrations the same way.

- **Runs in your own subscription** as an Azure Function App with a small web UI — nothing is
  hosted by a third party.
- **Least privilege:** the bot is only granted access to the DNS zones, Key Vaults and target
  resources you list, one role assignment per resource.
- **One command to deploy**, no .NET SDK or Node.js needed: published releases are deployed
  straight from this repository's [GitHub Releases](https://github.com/malmesater/Azure-Certificate-Automation/releases).

## What it can do

| Area | Supported |
| --- | --- |
| Certificate authorities | Any ACME v2 CA — Let's Encrypt, ZeroSSL, Google Trust Services, commercial ACME CAs with External Account Binding |
| DNS-01 validation | Azure DNS, Azure Private DNS, and about a dozen other providers (Cloudflare, Route 53, GoDaddy, Google Cloud DNS, …) |
| Azure services | App Service, Front Door / CDN, Application Gateway, API Management, Container Apps, AKS |
| Servers | Azure VMs and Azure Arc-enabled machines: Linux with Nginx or Apache2, Windows with IIS, Remote Desktop Gateway or a whole Remote Desktop Services deployment |
| Entra ID | Client secret and certificate rotation for App Registrations and Enterprise Applications |
| Notifications | Webhooks (Slack, Teams, generic), e-mail, and tickets in Jira, ServiceNow, Zendesk, Freshservice, Freshdesk, TOPdesk, Zammad or any REST service desk |

See [Deployment/docs/setup/](Deployment/docs/setup/README.md) for how each target works and the
exact access it needs.

## Quick start

You need an Azure subscription where you can create resources and role assignments (Owner, or
Contributor plus Role Based Access Control Administrator).

### From the Azure portal

[![Deploy to Azure](https://aka.ms/deploytoazurebutton)](https://portal.azure.com/#create/Microsoft.Template/uri/https%3A%2F%2Fraw.githubusercontent.com%2Fmalmesater%2FAzure-Certificate-Automation%2Fmain%2FDeployment%2Finfrastructure%2Fportal.json/uiFormDefinitionUri/https%3A%2F%2Fraw.githubusercontent.com%2Fmalmesater%2FAzure-Certificate-Automation%2Fmain%2FDeployment%2Finfrastructure%2FuiFormDefinition.json)

Pick a subscription, a region and a short prefix for the resource names; the latest release is
deployed into a resource group of its own. No tools needed.

[![Deploy to Azure (Enterprise)](https://aka.ms/deploytoazurebutton)](https://portal.azure.com/#create/Microsoft.Template/uri/https%3A%2F%2Fraw.githubusercontent.com%2Fmalmesater%2FAzure-Certificate-Automation%2Fmain%2FDeployment%2Finfrastructure%2Fportal.json/uiFormDefinitionUri/https%3A%2F%2Fraw.githubusercontent.com%2Fmalmesater%2FAzure-Certificate-Automation%2Fmain%2FDeployment%2Finfrastructure%2FuiFormDefinition.enterprise.json)

**Enterprise:** deploys into your own virtual network, with private endpoints and sign-in required.
Run `Deployment/Pre-install.ps1` first, and make sure AutoCert can reach GitHub — see
[Deploy to Azure from GitHub](Deployment/docs/setup/enterprise/README.md#deploy-to-azure-from-github).

### With the scripts

Needs the [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli) and
[PowerShell 7](https://learn.microsoft.com/powershell/scripting/install/installing-powershell), and
is the way to grant AutoCert access to your DNS zones and the resources it pushes certificates to.

```powershell
git clone https://github.com/malmesater/Azure-Certificate-Automation.git
cd Azure-Certificate-Automation
az login
.\Deployment\Deploy.ps1
```

The first run copies the settings templates into `Deployment/settings/` (your own copies, ignored
by git) and stops. Fill them in — at least the naming prefix and subscription in
`naming.settings.json` and `default.settings.json` — then run `Deploy.ps1` again. It deploys the
infrastructure and the latest release in one ARM deployment. Add `-WhatIf` to preview the changes
first. Deployed from the portal first? `.\Deployment\Upgrade.ps1 -ResourceGroup <rg> -FunctionAppName <name>`
brings that deployment under the scripts.

### Then

Turn on sign-in for the web UI, open it at `https://<function-app-name>.azurewebsites.net/`,
pick your DNS provider and ACME CA on the **Setup** page, and issue your first certificate. The
[Quick start guide](Deployment/docs/getting-started/quickstart.md) walks through every step.

> **Regulated or platform-governed tenant?** `Deploy.ps1 -Enterprise` deploys into your own VNet
> with private endpoints, no storage account keys, App Service Authentication and central
> diagnostics. See [Enterprise deployment](Deployment/docs/setup/enterprise/README.md).

## Updating

| You want to | Run |
| --- | --- |
| Move to a newer release | `.\Deployment\Update.ps1` — only replaces the code; settings made in the web UI are untouched |
| Pin or roll back a version | `.\Deployment\Update.ps1 -Version 1.2.1` |
| Pick up infrastructure changes | `.\Deployment\Upgrade.ps1`, then `.\Deployment\Deploy.ps1` |

`Deploy.ps1` redeclares the Function App's whole app-settings list, so `Upgrade.ps1` first copies
the settings you made in the web UI into your parameters file. `Deploy.ps1` refuses to run if it
would lose any of them.

The running app checks for new releases daily: the web UI's footer says when one is available, and
every notification channel you have set up (Slack, Teams, e-mail, service desk) is told once per new
version.

## Where packages come from

`Deployment/settings/release.settings.json` decides:

- **`"source": "github"`** (the default in this repository) — published releases from GitHub
  Releases. Nothing to build, no storage account.
- **`"source": "storage"`** — your own builds, published by `Development/Release.ps1` to a storage
  account of your own. Needs the .NET SDK and Node.js on the machine that builds, and is what
  `Deploy.ps1 -BuildFromSource` and preview builds use.

See [Deployment & releases](Deployment/docs/features/deployment-releases/README.md).

## Architecture at a glance

```
Subscription
├── contoso-rg-bot-p                  [Deployment/infrastructure/main.bicep]
│   Function App (Flex Consumption) with the web UI | Storage (state + target registry)
│   Key Vault | Application Insights | Log Analytics | optional Event Grid bridge
│
└── your resources — DNS zones, App Services, Front Door profiles, gateways, VMs, Arc machines …
    each one granted to the bot individually
```

Names come from `Deployment/settings/naming.settings.json` — see
[Naming](Deployment/docs/reference/naming.md). Compute, storage, Key Vault and Log Analytics can each
be placed in a resource group or subscription of their own, e.g. for a hub-and-spoke landing zone —
see [Configuration](Deployment/docs/reference/configuration.md).

## Documentation

- [Documentation home](Deployment/docs/README.md) — start here
- [Getting started](Deployment/docs/getting-started/README.md) — requirements, quick start, Azure setup
- [Setup guides](Deployment/docs/setup/README.md) — one per target type, with the access each needs
- [Features](Deployment/docs/features/README.md) — how renewal, distribution, rotation and notifications work
- [Security](Deployment/docs/security/README.md) — what the system protects and how
- [Troubleshooting](Deployment/docs/troubleshooting/README.md) and [FAQ](Deployment/docs/troubleshooting/faq.md)
- [Changelog](CHANGELOG.md)

## Repository layout

```
├── Deployment/        everything needed to deploy and update: scripts, Bicep, settings templates, docs
│   ├── Deploy.ps1 · Update.ps1 · Upgrade.ps1 · Pre-install.ps1
│   ├── infrastructure/   Bicep templates (plus their compiled ARM JSON)
│   ├── settings/templates/   the settings files you copy and fill in
│   ├── lib/ · tools/     script helpers
│   └── docs/
└── Development/       source code, tests and build tooling
    ├── src/ · tests/ · agents/   C# solution, xUnit tests, VM/Arc agent scripts
    ├── Release.ps1 · Upload.ps1   build and publish to your own release storage
    └── docs/          internal architecture and function reference
```

## Contributing and security

Issues and pull requests are welcome — see [CONTRIBUTING.md](CONTRIBUTING.md). Please report
vulnerabilities privately as described in [SECURITY.md](SECURITY.md), not in a public issue.

## Licence

Licensed under the Apache License, Version 2.0 — see [LICENSE](LICENSE) and [NOTICE](NOTICE).
