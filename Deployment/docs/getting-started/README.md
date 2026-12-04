# Getting Started with Azure Certificate Automation

Complete step-by-step guides to deploy and configure the bot for the first time.

## 📚 In This Section

- **[Requirements](requirements.md)** — Everything you need before you start
- **[Quick Start (5 minutes)](quickstart.md)** — Fastest path to a working deployment
- **[Deployment & Setup](deployment-setup.md)** — Infrastructure deployment and initial configuration
- **[Azure Portal Setup](azure-setup.md)** — Step-by-step Azure and Entra ID portal configuration

## 🎯 Choose Your Path

### Path 1: Quick Deployment (Recommended for first-time users)
**Time: ~15 minutes**

1. Review [system requirements](requirements.md)
2. Follow [Quick Start](quickstart.md)
3. Complete [Azure Portal Setup](azure-setup.md)
4. Configure DNS provider in Settings page

👉 Start with: **[Quick Start](quickstart.md)**

### Path 2: Your own builds, or a custom deployment

1. Read [Deployment & Setup](deployment-setup.md) — building from source, your own release storage,
   and deploying without the scripts
2. Configure [RBAC manually](../setup/README.md) where you need to — general overview, then each target's own `access.md`
3. Complete [Azure Portal Setup](azure-setup.md)

👉 Start with: **[Deployment & Setup](deployment-setup.md)**

### Path 3: Pipelines

1. Prepare the [settings files](deployment-setup.md#the-settings-files)
2. Follow [Deploying from a pipeline](deployment-setup.md#deploying-from-a-pipeline)

👉 Start with: **[Deployment & Setup](deployment-setup.md#deploying-from-a-pipeline)**

---

## ⚡ 30-Second Overview

**What is Azure Certificate Automation?**

A system that automatically:
1. **Issues & renews** TLS certificates (via Let's Encrypt or any ACME CA) using DNS-01 challenges
2. **Stores** certificates in Azure Key Vault
3. **Distributes** renewed certificates to Azure App Services, Front Door, Application Gateways, Arc machines and native VMs (Nginx/Apache2/IIS)
4. **Rotates** Entra ID (Azure AD) application credentials (client secrets & certificates)
5. **Notifies** you by webhook (Slack, Teams, generic), e-mail, or a ticket in your service desk

All automated, no manual intervention needed.

---

## 🔑 Prerequisites

See **[Requirements](requirements.md)** for the full checklist — Azure subscription permissions,
local tooling, and DNS provider readiness — before you start.

---

## ✅ What You'll Have After Setup

After following these guides, you'll have:

✓ A **Function App** running the bot (in your subscription)
✓ An **Azure Key Vault** storing certificates and secrets
✓ A **Storage account** for the bot's state and the target registry
✓ A **DNS provider** configured for ACME challenges
✓ A **web UI** accessible at `https://<your-function-app>.azurewebsites.net/`
✓ Automatic **certificate renewal** (30 days before expiry by default)
✓ Ready to **register distribution targets** (App Services, Arc machines, etc.) — see [Setup Guides](../setup/README.md)

---

## 📖 Next Steps

Choose your deployment path above, or jump to:

- **[Quick Start](quickstart.md)** — Deploy in 5 minutes (recommended)
- **[Deployment & Setup](deployment-setup.md)** — Full deployment guide
- **[Setup Guides](../setup/README.md)** — Register distribution targets and grant access after deployment

---

## ❓ Common Questions

**Q: Can I deploy to multiple subscriptions?**
A: Yes. The bot can manage DNS zones and distribution targets in other subscriptions than its own. See [Deployment & Setup](deployment-setup.md#multi-subscription-setup).

**Q: What if I'm not on Azure DNS?**
A: You can use about a dozen other DNS providers (Cloudflare, Route 53, GoDaddy, etc.). See [DNS Zones & Providers](../setup/dns-zones/README.md).

**Q: Can I update an existing deployment?**
A: Yes. Use `Deployment/Update.ps1` for app updates or `Deployment/Upgrade.ps1` for infrastructure changes — see [Deployment & Setup](deployment-setup.md).

**Q: Is it secure?**
A: Yes, once [Web GUI RBAC is set up](azure-setup.md#web-gui-rbac) — the bot uses system-assigned managed identities, RBAC, and Azure Key Vault. A standard deployment left without App Service Authentication configured is **not** a supported production posture: every API endpoint, not only the web UI, depends on it. See [Setup Guides](../setup/README.md) for how permissions work.

---

**Ready? Start with [Quick Start](quickstart.md)** 🚀
