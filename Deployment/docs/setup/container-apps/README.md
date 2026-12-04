# Container Apps — Setup Guide

Push renewed certificates onto an Azure Container App's custom domain.

**Distribution target type:** `azure.container-apps`
**Transport:** Azure Resource Manager API
**Auto-bind:** Yes, for subdomains only

## Why This One's Different

Every other target this bot distributes to is a single ARM resource. A Container Apps custom
domain certificate spans **two**:

- The certificate itself is uploaded to the app's **Managed Environment**
  (`Microsoft.App/managedEnvironments/certificates`) — a sibling resource, not a child of the app.
- The custom domain binding that references it lives on the **Container App** itself
  (`configuration.ingress.customDomains`).

The target's `environmentName` parameter (plus optional `environmentResourceGroup` when the
environment lives in a different resource group than the app) tells the bot where the first piece
lives; `resourceGroup`/`resourceName` are the app itself, same as every other target.

## How It Works

```
1. Certificate renewed
   ↓
2. Finds custom domains on the app matching the certificate's DNS names
   ↓
3. For unbound (non-wildcard) domains:
   - Creates CNAME + "asuid." verification TXT record (same convention as App Service)
   - Adds the custom domain to the app
   ↓
4. Creates/refreshes the Managed Environment certificate resource
   ↓
5. Binds each matching custom domain's SNI SSL to that certificate
```

Custom domain auto-bind works exactly like [App Services](../app-services/README.md#how-it-works)
— the same `asuid.<hostName>` TXT record convention, since Container Apps uses App Service's own
domain-ownership check. The same two cases (apex/root domains, wildcards) never auto-bind.

The target's `certificateSource` parameter selects how the environment certificate itself is
populated (default: `keyVaultReference`):

### `keyVaultReference` (default, recommended)

The environment certificate resource references the certificate by its *versionless* Key Vault
secret URI plus an identity (`identity` parameter — a user-assigned identity's full resource ID,
or the literal string `"System"` for the environment's system-assigned identity). Once that link
exists, Azure keeps the certificate in sync with new Key Vault secret versions on its own — on a
routine rotation, this distributor does nothing at the certificate level as long as the link
hasn't drifted. Requires the environment to have a managed identity granted "Key Vault Secrets
User" on the certificate's Key Vault — see [Requirements](requirements.md).

### `pfx`

The bot reads the raw PFX bytes directly from its own Key Vault and embeds them into the
environment certificate resource — no environment-side identity or Key Vault RBAC grant needed,
but a fresh upload on **every** rotation instead of just the first bind.

## In This Guide

- [Requirements](requirements.md) — one-time prerequisites on the app/environment
- [`access.md`](access.md) — RBAC roles and how to grant them
- [`configuration.md`](configuration.md) — registering the target in the web UI, and verifying it worked
- [`troubleshooting.md`](troubleshooting.md) — common issues

## See Also

- [Distribution Engine](../../../../Development/docs/applications/distribution-engine.md) — how distribution works across all targets
- [Setup Guides Index](../README.md) — all distribution targets
