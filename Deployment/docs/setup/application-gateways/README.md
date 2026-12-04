# Application Gateways — Setup Guide

Push renewed certificates onto Azure Application Gateway's SSL certificates and force an
immediate refresh.

**Distribution target type:** `azure.application-gateway`
**Transport:** Azure Resource Manager API
**Auto-bind:** No — manual listener configuration

## How It Works

The target's `certificateSource` parameter selects one of two mechanisms:

### `keyVaultReference` (default)

Unlike App Service and Front Door, the certificate isn't re-imported on each renewal:

```
1. Certificate renewed/issued
   ↓
2. Distribution Engine checks for a matching SSL certificate on Application Gateway
   ↓
3. If it doesn't exist: creates it, linked to a versionless Key Vault secret URI
   ↓
4. If it exists: updates its Key Vault reference if it changed
   ↓
5. Forces an immediate PUT/refresh on the gateway
   (without this, the gateway waits ~4 hours for its own Key Vault poll)
   ↓
6. Verifies an HTTPS listener references the SSL certificate
   (non-blocking warning if no listener matches the certificate's DNS names)
```

Application Gateway uses a **versionless Key Vault secret URI**, so it auto-polls Key Vault for
new versions on its own — the distributor just ensures the link exists and forces an immediate
refresh instead of waiting for the gateway's ~4-hour polling interval. This mode requires a
gateway-side managed identity — see [Requirements](requirements.md).

### `pfx`

The bot reads the raw PFX bytes directly from its own Key Vault (already covered by its existing
Key Vault RBAC) and embeds them into the SSL certificate's `data`/`password` fields via ARM,
instead of linking by reference:

```
1. Certificate renewed/issued
   ↓
2. Distribution Engine reads the certificate's PFX from the bot's own Key Vault
   ↓
3. Compares the certificate's public bytes against what's already on the gateway
   - Already up to date? Skip — no PUT issued.
   ↓
4. Generates a fresh random password (in memory only, never persisted) and embeds
   the certificate + password directly into the SSL certificate entry
   ↓
5. Issues a single PUT with the new certificate data
   ↓
6. Verifies an HTTPS listener references the SSL certificate
   (non-blocking warning if no listener matches the certificate's DNS names)
```

The gateway never talks to Key Vault itself in this mode, so **no gateway-side managed identity or
Key Vault RBAC grant is required at all** — only the bot's own `Network Contributor` role on the
gateway and its subnet (needed for both certificate sources — see [`access.md`](access.md)).

## In This Guide

- [Requirements](requirements.md) — one-time prerequisites on the gateway itself
- [`access.md`](access.md) — RBAC roles and how to grant them
- [`configuration.md`](configuration.md) — registering the target in the web UI, and verifying it worked
- [`troubleshooting.md`](troubleshooting.md) — common issues

## See Also

- [Distribution Engine](../../../../Development/docs/applications/distribution-engine.md) — how distribution works across all targets
- [Setup Guides Index](../README.md) — all distribution targets
