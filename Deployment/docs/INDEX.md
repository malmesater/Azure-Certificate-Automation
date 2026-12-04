# Azure Certificate Automation — Documentation Index

Welcome to the complete documentation for Azure Certificate Automation. Use this index to quickly find what you need.

## 🚀 Quick Navigation

### New to this project?
Start here with step-by-step guides:
- **[Getting Started Guide](getting-started/README.md)** — First-time setup, deployment, and configuration
- **[Requirements](getting-started/requirements.md)** — Everything you need before you start
- **[Quick Start (5 minutes)](getting-started/quickstart.md)** — Deploy your first instance

### Need to set up the bot?
- **[Deployment & Setup](getting-started/deployment-setup.md)** — Infrastructure deployment and configuration
- **[Azure Portal Setup](getting-started/azure-setup.md)** — Step-by-step Azure/Entra ID portal configuration
  - **[Web GUI RBAC](getting-started/azure-setup.md#web-gui-rbac)** — Who can sign in to the web UI and what they're allowed to do once they're in (not to be confused with the bot's own permissions on your Azure resources, below)

### Installing, configuring, or granting access to something?
- **[Setup Guides](setup/README.md)** — Everything you configure yourself: settings files, Azure CLI, Azure Portal, and the web UI
  - Each target folder below has its own `requirements.md` — one-time manual prerequisites on that target resource, to complete before registering it in the web UI
  - [App Service Sites](setup/app-services/README.md)
  - [Application Gateways](setup/application-gateways/README.md)
  - [API Management](setup/api-management/README.md)
  - [Front Door / CDN Profiles](setup/azure-front-doors/README.md) — also the supported way to put HTTPS on a [Storage static website](setup/azure-front-doors/storage-static-websites.md)
  - [Container Apps](setup/container-apps/README.md)
  - [Azure Kubernetes Service (AKS)](setup/aks/README.md) — Key Vault → Kubernetes TLS secret via the Secrets Store CSI driver
  - [Arc-Enabled Machines](setup/azure-arc-machines/README.md) (Linux Nginx / Apache2, Windows IIS / Apache2 / Remote Desktop Gateway / Remote Desktop Services)
  - [Native Azure Virtual Machines](setup/azure-virtual-machines/README.md) (Linux Nginx / Apache2, Windows IIS / Apache2 / Remote Desktop Gateway / Remote Desktop Services)
  - [DNS Zones & Providers](setup/dns-zones/README.md) — Azure DNS plus ~13 non-Azure providers
  - [Enterprise Deployment Mode](setup/enterprise/README.md) — VNet, private endpoints, Easy Auth
  - [Entra ID Credential Rotation](setup/entra-id/README.md) — Graph permissions, app ownership

### Security
- **[Security](security/README.md)** — What the system protects, its trust boundaries, and the control at each one
- **[Reporting a vulnerability](../../SECURITY.md)** — privately, not in a public issue

### Reference documentation
- **[API Reference](reference/api-reference.md)** — Complete HTTP API endpoints and payloads
- **[Configuration Reference](reference/configuration.md)** — All app settings and environment variables, and the deployment settings files
- **[Naming](reference/naming.md)** — The resource naming convention and how `naming.settings.json` drives it

### Troubleshooting & Help
- **[Troubleshooting Guide](troubleshooting/README.md)** — Common issues and solutions
- **[FAQ](troubleshooting/faq.md)** — Frequently asked questions

### Advanced topics
- **[Features Deep Dive](features/README.md)** — Detailed technical documentation
  - [Certificate Lifecycle](features/certificate-lifecycle/README.md)
  - [Distribution System](features/distribution/README.md)
  - [Entra Credential Rotation](features/entra-credential-rotation/README.md)
  - [Notifications](features/notifications/README.md)
  - [Compliance and reporting](features/compliance-reporting/README.md)
  - [Web UI Architecture](features/web-ui/README.md)
  - [Deployment & Releases](features/deployment-releases/README.md)

### For developers & contributors
- **[Contributing](../../CONTRIBUTING.md)** — Reporting bugs, pull requests, building and testing
- **[Applications](../../Development/docs/applications/README.md)** / **[Functions Reference](../../Development/docs/functions/README.md)** — internal architecture, next to the source

---

## 📋 Documentation Structure

```
Deployment/docs/
├── INDEX.md                           # You are here
├── README.md                          # Main documentation entry point
├── getting-started/                   # First-time setup & deployment
├── setup/                             # Install/configure/access guides, one folder per target
├── reference/                         # API and config reference
├── security/                          # Security model and trust boundaries
├── troubleshooting/                   # Issues and FAQ
└── features/                          # Feature deep-dives (technical, "how it works")

Development/docs/                      # internal architecture, next to the source
├── applications/                      # Bot applications (ACME, Distribution, Entra, Web UI)
└── functions/                         # Timer and HTTP function reference
```

## 🔍 Quick Search by Use Case

**I want to...**

| Task | Go to |
|------|-------|
| Deploy this for the first time | [Getting Started](getting-started/README.md) → [Deployment](getting-started/deployment-setup.md) |
| Configure Azure DNS for ACME challenges | [DNS Zones & Providers](setup/dns-zones/README.md) |
| Push certificates to App Services | [App Service Sites](setup/app-services/README.md) |
| Rotate Entra ID credentials | [Entra ID Setup](setup/entra-id/README.md) — [internal reference](../../Development/docs/applications/entra-credential-rotation.md) |
| Set up Slack/Teams notifications | [Features — Notifications](features/notifications/README.md) |
| Add a new distribution target | [internal Functions Reference](../../Development/docs/functions/README.md) — Distribution Target API |
| Grant the bot access to your Azure resources (the bot's own permissions, not sign-in) | [Setup Guides](setup/README.md) — general RBAC overview and per-target `access.md` |
| Control who can sign in to the web UI and what they can do there | [Web GUI RBAC](getting-started/azure-setup.md#web-gui-rbac) |
| Understand how certificates renew | [Features — Certificate Lifecycle](features/certificate-lifecycle/README.md) |
| Deploy behind a private VNet / Easy Auth | [Enterprise Deployment Mode](setup/enterprise/README.md) |
| Debug a failed certificate renewal | [Troubleshooting](troubleshooting/README.md) |
| Understand the security model before touching auth, secrets or RBAC | [Security](security/README.md) |
| Report a vulnerability | [SECURITY.md](../../SECURITY.md) |
| Develop / contribute | [CONTRIBUTING.md](../../CONTRIBUTING.md) |

## 📞 Support & Links

- **README:** [`../../README.md`](../../README.md) — Overview and quick start
- **Changelog:** [`../../CHANGELOG.md`](../../CHANGELOG.md) — Version history
- **Contributing:** [`../../CONTRIBUTING.md`](../../CONTRIBUTING.md) — Bugs, pull requests, building
- **Security:** [`../../SECURITY.md`](../../SECURITY.md) — Reporting a vulnerability
- **License:** [`../../LICENSE`](../../LICENSE) — Apache 2.0
- **Notices:** [`../../NOTICE`](../../NOTICE) — Third-party attributions
