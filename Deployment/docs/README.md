# Azure Certificate Automation — Documentation

Everything you need to deploy, configure and run Azure Certificate Automation (AutoCert).

## New here? Start with

- **[Quick start](getting-started/quickstart.md)** — the shortest path to a running bot and a first certificate
- **[Getting started](getting-started/README.md)** — requirements, the full deployment guide, and Azure/Entra ID setup
- **[Documentation index](INDEX.md)** — every page, grouped by what you want to do

## Browse by topic

### Deploying
- **[Getting started](getting-started/README.md)**
  - [Requirements](getting-started/requirements.md) — what you need before the first deployment
  - [Quick start](getting-started/quickstart.md)
  - [Deployment & setup](getting-started/deployment-setup.md) — every deployment option in detail
  - [Azure portal setup](getting-started/azure-setup.md) — sign-in for the web UI and who can do what in it
- **[Enterprise deployment mode](setup/enterprise/README.md)** — VNet integration, private endpoints, no storage keys, App Service Authentication (`Deploy.ps1 -Enterprise`)
- **[Deployment & releases](features/deployment-releases/README.md)** — where packages come from, updating, and the safety checks before a deployment

### Setup guides — one per target
- **[Setup guides](setup/README.md)** — what each target needs and the access the bot gets
  - [App Service](setup/app-services/README.md)
  - [Application Gateway](setup/application-gateways/README.md)
  - [Front Door / CDN](setup/azure-front-doors/README.md) — also how HTTPS is put on a [Storage static website](setup/azure-front-doors/storage-static-websites.md)
  - [API Management](setup/api-management/README.md)
  - [Container Apps](setup/container-apps/README.md)
  - [Azure Kubernetes Service (AKS)](setup/aks/README.md)
  - [Azure Arc-enabled machines](setup/azure-arc-machines/README.md) and [Azure virtual machines](setup/azure-virtual-machines/README.md) — Linux with Nginx or Apache2; Windows with IIS, Apache2, Remote Desktop Gateway or Remote Desktop Services
  - [DNS zones & providers](setup/dns-zones/README.md) — Azure DNS, Azure Private DNS and about a dozen other providers
  - [Entra ID credential rotation](setup/entra-id/README.md) — Graph permissions and app ownership

### How it works
- **[Features](features/README.md)**
  - [Certificate lifecycle](features/certificate-lifecycle/README.md)
  - [Distribution](features/distribution/README.md)
  - [Entra ID credential rotation](features/entra-credential-rotation/README.md)
  - [Notifications](features/notifications/README.md) — webhooks, e-mail and service desk tickets
  - [Compliance and reporting](features/compliance-reporting/README.md)
  - [Web UI](features/web-ui/README.md)
- **[Security](security/README.md)** — what the system protects, its trust boundaries, and the control at each one

### Reference
- [Configuration](reference/configuration.md) — app settings and the deployment settings files
- [API reference](reference/api-reference.md) — the HTTP API behind the web UI
- [Naming](reference/naming.md) — how resource names are built

### Help
- [Troubleshooting](troubleshooting/README.md)
- [FAQ](troubleshooting/faq.md)

### Inside the code
Architecture and a reference for every function live next to the source, in
[Development/docs/](../../Development/docs/README.md).

## What AutoCert does

1. **TLS certificates** — issues and renews ACME certificates (Let's Encrypt by default, any ACME v2
   CA) with DNS-01 validation, stores them in Azure Key Vault, and pushes every renewal to the
   services and servers that use it: App Service, Front Door / CDN, Application Gateway,
   API Management, Container Apps, AKS, and Azure or Azure Arc-enabled Linux and Windows machines.
2. **Entra ID credentials** — rotates client secrets and certificates on App Registrations and
   Enterprise Applications, and stores the new ones in Key Vault.

Everything runs in one **Azure Function App** in your own subscription, with a **web UI** for
configuration and monitoring.

## Architecture overview

```
Subscription
├── contoso-rg-bot-p (the bot's resource group)
│   ├── Function App (the bot, serving the web UI)
│   ├── Key Vault (certificates and secrets)
│   ├── Storage account (state and registry tables)
│   └── Application Insights + Log Analytics (monitoring)
│
└── Your resources (any subscription or region)
    ├── DNS zones
    ├── App Service sites, Front Door profiles, gateways, …
    ├── Virtual machines and Arc machines
    └── Entra ID applications
```

## Technology

| Component | Technology |
|---|---|
| Language | C# on .NET 10 |
| Runtime | Azure Functions v4 (isolated worker), Durable Functions |
| Certificate store | Azure Key Vault |
| Deployment | Bicep, PowerShell 7 and the Azure CLI |
| Web UI | Vue 3, TypeScript, Vite |
| Distribution | Azure Resource Manager SDK, VM and Arc run commands |
| Entra ID | Microsoft Graph SDK |
| Notifications | Webhooks (Slack, Teams, generic), e-mail, service desk tickets |
| Telemetry | OpenTelemetry → Application Insights |

## Project files

| File | Purpose |
|---|---|
| [README.md](../../README.md) | Project overview and quick start |
| [CHANGELOG.md](../../CHANGELOG.md) | What changed in each release |
| [CONTRIBUTING.md](../../CONTRIBUTING.md) | Reporting bugs and contributing changes |
| [SECURITY.md](../../SECURITY.md) | Reporting a vulnerability privately |
| [LICENSE](../../LICENSE) | Apache License 2.0 |
