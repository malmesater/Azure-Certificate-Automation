# Front Door / CDN Profiles — Setup Guide

Push certificates to Azure Front Door Standard/Premium profiles and update custom domain TLS
settings.

**Distribution target type:** `azure.front-door`
**Transport:** Azure Resource Manager API
**Auto-bind:** Yes, for subdomains only

## How It Works

Similar to App Service:

```
1. Certificate renewed
   ↓
2. Creates Microsoft.Cdn/profiles/secrets
   ↓
3. Finds custom domains matching certificate DNS names
   ↓
4. Updates TLS settings to reference the new certificate
   ↓
5. For unbound domains:
   - Creates CNAME + validation record
   - Associates with endpoint + route
```

Custom domain auto-bind works the same way as App Service, using a `_dnsauth.` verification TXT
record instead of `asuid.`; the same two cases (apex/root domains, wildcards) never auto-bind —
see [App Services](../app-services/README.md#how-it-works) for why.

Front Door requires explicit **endpoint + route** configuration, unlike App Service, since a
validated custom domain has to be explicitly associated with a route before traffic serves through
it. Get these from Front Door → **Origins** (endpoint) and Front Door → **Routes** (route name).

## In This Guide

- [Requirements](requirements.md) — one-time prerequisites on the Front Door profile
- [`access.md`](access.md) — RBAC roles and how to grant them
- [`configuration.md`](configuration.md) — registering the target in the web UI, and verifying it worked
- [`troubleshooting.md`](troubleshooting.md) — common issues
- [`storage-static-websites.md`](storage-static-websites.md) — using this target to put a
  certificate in front of an Azure Storage static website (Storage itself can't hold a TLS
  certificate, with or without the bot)

## See Also

- [Distribution Engine](../../../../Development/docs/applications/distribution-engine.md) — how distribution works across all targets
- [Setup Guides Index](../README.md) — all distribution targets
