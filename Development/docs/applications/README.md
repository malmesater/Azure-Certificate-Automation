# Applications — Complete Reference

Detailed documentation for each application component that makes up Azure Certificate Automation.

## 📚 Applications Overview

| Application | Purpose | Technology |
|---|---|---|
| **[ACME Client](acme-client.md)** | Issue and renew TLS certificates via ACME (Let's Encrypt, etc.) | C# library, ACME v2 protocol |
| **[Distribution Engine](distribution-engine.md)** | Push renewed certificates to target platforms | Azure Resource Manager, Arc runCommand |
| **[Entra ID Credential Rotation](entra-credential-rotation.md)** | Rotate Entra ID (Azure AD) application secrets and certificates | Microsoft Graph SDK |
| **[Web UI Dashboard](web-ui.md)** | User-friendly interface for configuration and monitoring | Vue 3 + TypeScript + Vite |

---

## Quick Reference

### ACME Client
- **Location:** [`src/AutoCert.Acme/`](../../src/AutoCert.Acme/)
- **Responsibility:** Certificate issuance and renewal via ACME protocol
- **Supports:** Let's Encrypt, any ACME v2 CA
- **Challenge type:** DNS-01 (domain validation via DNS TXT record)

### Distribution Engine
- **Location:** [`src/AutoCert.Distribution/`](../../src/AutoCert.Distribution/)
- **Responsibility:** Push certificates to Azure resources
- **Targets:** App Service, Front Door, Arc machines (Nginx/Apache2/IIS)
- **Method:** Azure ARM API, Arc runCommand

### Entra ID Credential Rotation
- **Location:** [`src/AutoCert.Entra/`](../../src/AutoCert.Entra/)
- **Responsibility:** Rotate application secrets and certificates in Entra ID
- **Supports:** App Registrations, Enterprise Applications
- **Graph permission:** Application.ReadWrite.OwnedBy

### Web UI Dashboard
- **Location:** [`src/AutoCert.App/ClientApp/`](../../src/AutoCert.App/ClientApp/)
- **Responsibility:** Configuration, certificate management, monitoring
- **Pages:** Setup, Certificates, Automation, Entra ID Applications, App Proxies
- **Access control:** App Service Authentication (Easy Auth)

---

## Choose Your Application

### 🔐 Need to understand certificate issuance?
→ **[ACME Client](acme-client.md)**
- How certificates are requested from Let's Encrypt
- DNS-01 challenge process
- Certificate storage in Key Vault
- Renewal scheduling

### 📤 Need to deploy certificates to servers?
→ **[Distribution Engine](distribution-engine.md)**
- How certificates reach your App Services
- How certificates reach your Arc machines
- Auto-binding and verification
- Target registry and monitoring

### 🔄 Need to rotate Entra ID credentials?
→ **[Entra ID Credential Rotation](entra-credential-rotation.md)**
- Rotating application secrets
- Rotating certificate credentials
- Ownership and permissions
- Graph API integration

### 🎨 Need to use the web interface?
→ **[Web UI Dashboard](web-ui.md)**
- Pages and features
- How to configure settings
- How to manage certificates
- How to set up distribution targets
- Access control and app roles

---

## Common Workflows

### Issue a new certificate
1. **ACME Client** receives request
2. Contacts ACME CA (Let's Encrypt)
3. Creates DNS-01 challenge
4. **Distribution Engine** (DNS Challenge) creates `_acme-challenge` TXT record
5. ACME CA validates challenge
6. **ACME Client** downloads certificate
7. Stores in Key Vault
8. Triggers distribution to registered targets

→ **See:** [ACME Client — Issuance Flow](acme-client.md#issuance-flow)

### Renew an expiring certificate
1. **Timer function** daily checks for expiring certificates
2. Triggers renewal orchestration (same as issuance)
3. **ACME Client** requests new certificate
4. **Distribution Engine** pushes to all registered targets
5. Sends webhook notification (Slack/Teams/etc.)

→ **See:** [ACME Client — Renewal Scheduling](acme-client.md#renewal-scheduling)

### Push certificate to App Service
1. **Distribution Engine** receives distribution request
2. Resolves App Service resource in Azure
3. Creates `Microsoft.Web/certificates` resource in Key Vault
4. Updates SSL bindings on the site
5. Records result in target registry

→ **See:** [Distribution Engine — App Service Target](distribution-engine.md#azure-app-service)

### Rotate Entra ID application secret
1. **Timer function** checks for scheduled rotations
2. **Entra ID Credential Rotation** generates new secret
3. Stores new secret in Key Vault
4. Updates the Entra ID app with new secret
5. Revokes old secret
6. Sends webhook notification

→ **See:** [Entra ID Credential Rotation — Secret Rotation](entra-credential-rotation.md#secret-rotation-flow)

---

## Architecture Diagram

```
┌─────────────────────────────────────────────────────────────┐
│                      Azure Function App                       │
├─────────────────────────────────────────────────────────────┤
│                                                               │
│  ┌─────────────┐    ┌─────────────┐    ┌─────────────┐     │
│  │ ACME Client │    │ Distribution│    │   Entra ID  │     │
│  │             │    │   Engine    │    │  Credential │     │
│  │ • Issue     │    │             │    │  Rotation   │     │
│  │ • Renew     │    │ • Push certs│    │             │     │
│  │ • Revoke    │    │ • Monitor   │    │ • Rotate    │     │
│  │ • DNS-01    │    │ • Registry  │    │   secrets   │     │
│  └──────┬──────┘    └──────┬──────┘    └──────┬──────┘     │
│         │                  │                   │             │
│  ┌──────────────────────────────────────────────────────┐   │
│  │            Web UI Dashboard (Vue 3)                  │   │
│  │  • Setup • Certificates • Automation • Entra Apps   │   │
│  └──────────────────────────────────────────────────────┘   │
│                                                               │
└─────────────────────────────────────────────────────────────┘
         │                      │                  │
         ▼                      ▼                  ▼
   ┌─────────────┐      ┌──────────────┐    ┌──────────────┐
   │  Azure Key  │      │  Let's       │    │   Microsoft  │
   │  Vault      │      │  Encrypt     │    │   Graph      │
   │             │      │  (ACME CA)   │    │  (Entra ID)  │
   │ • Certs     │      │              │    │              │
   │ • Secrets   │      │ • Certificate│    │ • Apps       │
   └─────────────┘      │   validation │    │ • Secrets    │
                        └──────────────┘    └──────────────┘

   ┌──────────────────────────────────────────────────────┐
   │          Distribution Targets                         │
   ├──────────────────────────────────────────────────────┤
   │  • App Service sites                                 │
   │  • Front Door profiles                               │
   │  • Arc machines (Nginx/Apache2/IIS)                 │
   │  • DNS zones (for CNAME verification)               │
   └──────────────────────────────────────────────────────┘
```

---

## Next Steps

- **Getting started?** → [Getting Started Guide](../../../Deployment/docs/getting-started/README.md)
- **Need detailed reference?** → Pick an application above
- **Looking for functions?** → [Functions Reference](../functions/README.md)
- **Setting up targets?** → [Setup Guides](../../../Deployment/docs/setup/README.md)

---

**See also:**
- [Features Deep Dive](../../../Deployment/docs/features/README.md) — Detailed technical documentation
- [API Reference](../../../Deployment/docs/reference/api-reference.md) — HTTP API endpoints
