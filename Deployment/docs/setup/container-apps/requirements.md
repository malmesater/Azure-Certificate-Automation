# Container Apps — Requirements

One-time, manual prerequisites on the Container App/Managed Environment itself — things this
deployment cannot automate, because they require authority over infrastructure this deployment
doesn't own (ingress, identity, and so on). Complete this page **before** registering the app on
the web UI's Automation page.

This is the mirror image of [`access.md`](access.md): `access.md` covers what the **bot's**
identity needs (which this deployment largely automates via `Deployment/settings/*.json`); this
page covers what the **app/environment itself** needs, which it never can.

## 1. Ingress must be enabled

The app must already have ingress enabled (external or internal) — a custom domain certificate has
nowhere to attach otherwise. Container App → **Ingress**.

## 2. Managed identity on the Managed Environment (`keyVaultReference` source only)

Skip this if every target you register against the environment uses the `pfx` certificate source
instead.

Enable a system- or user-assigned managed identity on the **Managed Environment** (not the app) —
Azure Portal: Managed Environment → **Identity**, or:

```powershell
az containerapp env identity assign --name <environment-name> --resource-group <rg> --system-assigned
```

Note the environment's **name** (and resource group, if different from the app's) — the
Automation page asks for both.

That identity then needs **Key Vault Secrets User** on the certificate's Key Vault. **The deployment
can grant this for you:** set `"keyVaultIdentity": "system"` (or `identityName` for a user-assigned
identity) on the app's entry in `containerapps.settings.json`, plus `keyVaults` for a vault
dedicated to it. See [`access.md`](access.md#auto-configure-add-to-deployment) and
[Target → Key Vault Access](../key-vault-access.md).

## 3. Custom domain DNS (optional — the bot can do this itself)

If the certificate's DNS name(s) aren't already custom domains on the app, and the bot has access
to a matching DNS zone (see [DNS Zones](../dns-zones/README.md)), it binds them automatically on
first distribution. Otherwise, bind manually first: Container App → **Custom domains**.

Once these are in place, continue to [`access.md`](access.md) to grant the bot the roles it needs.

## See Also

- [Setup Guide](README.md) — how Container Apps distribution works
- [Setup Guides Index](../README.md) — all distribution targets
