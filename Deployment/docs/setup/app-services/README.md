# App Service Sites — Setup Guide

Push renewed certificates onto Azure App Service SSL bindings, with automatic custom-domain
binding for subdomains.

**Distribution target type:** `azure.app-service`
**Transport:** Azure Resource Manager API
**Auto-bind:** Yes, for subdomains only

## How It Works

```
1. Certificate renewed/issued
   ↓
2. Distribution Engine imports certificate into Microsoft.Web/certificates
   ↓
3. Lists all hostnames bound to the App Service
   ↓
4. For each hostname matching certificate's DNS names:
   - Updates SSL binding to new certificate
   ↓
5. If certificate includes unbound domains:
   - Creates CNAME + domain verification record
   - Creates hostname binding
   - (Or records error if auto-bind fails)
```

Idempotent — skips entirely if every matching binding already references the current certificate
thumbprint.

**Auto-bind will NOT work for:**

- **Root/apex domains** (e.g. `example.com` itself) — requires an Azure DNS Alias record, not implemented.
- **Domains outside your Azure DNS zones** — the bot can't create the CNAME.
- **Wildcard DNS names** (e.g. `*.example.com`) — can't bind a wildcard to a specific hostname.

Manually bind apex domains once in App Service → Custom domains; distribution then keeps the SSL
binding on that hostname up to date automatically.

## In This Guide

- [Requirements](requirements.md) — one-time prerequisites on the App Service itself
- [`access.md`](access.md) — RBAC roles and how to grant them
- [`configuration.md`](configuration.md) — registering the target in the web UI, and verifying it worked
- [`troubleshooting.md`](troubleshooting.md) — common issues

## See Also

- [Distribution Engine](../../../../Development/docs/applications/distribution-engine.md) — how distribution works across all targets
- [Setup Guides Index](../README.md) — all distribution targets
