# Entra ID Credential Rotation — Setup Guide

Required only if you want the bot to rotate Entra ID (Azure AD) application credentials — client
secrets and certificate credentials — on App Registrations, App Proxies, and Enterprise
Applications.

This is **not** an Azure RBAC grant like the distribution targets. It's two separate things that
both have to be true before rotation will succeed for a given object:

1. **A Microsoft Graph API permission**, granted once for the whole tenant, so the bot can call
   Graph at all.
2. **The bot's identity added as an `Owner`** of each specific application/service principal it
   should be allowed to rotate — a per-object opt-in, matching the "nothing is granted unless you
   explicitly register it" philosophy used for every other target in this repo.

## In This Guide

- [Requirements](requirements.md) — granting the Graph permission
  and object ownership (the two things above), plus the optional reader app and sub-tenant setups
- [`configuration.md`](configuration.md) — registering applications for rotation in the web UI/API,
  and the daily directory sync
- [`troubleshooting.md`](troubleshooting.md) — common issues, gotchas, and how to revoke access

## See Also

- [Entra ID Credential Rotation (application)](../../../../Development/docs/applications/entra-credential-rotation.md) — how rotation works once it's set up: lifecycle, Key Vault storage, code components
- [Azure Portal Setup](../../getting-started/azure-setup.md) — broader initial Azure/Entra ID portal walkthrough
- [Setup Guides Index](../README.md) — all distribution targets
