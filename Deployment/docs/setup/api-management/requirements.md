# API Management — Requirements

One-time, manual prerequisites on the API Management service itself — things this deployment
cannot automate, because they require authority over infrastructure this deployment doesn't own
(enabling an identity, DNS, and so on). Complete this page **before** registering the service on
the web UI's Automation page.

This is the mirror image of [`access.md`](access.md): `access.md` covers what the **bot's**
identity needs (which this deployment largely automates via `Deployment/settings/*.json`); this
page covers what the **service itself** needs, which it never can.

These only apply to the `keyVaultReference` certificate source (the default) unless noted.

## 1. Managed Identity (`keyVaultReference` source only)

The API Management service needs a **system-assigned** or **user-assigned** managed identity
enabled — the bot cannot enable this for you. System-assigned is simpler (no client ID to track)
and is what this distributor defaults to when the target's `identityClientId` parameter is left
blank; set that parameter to a specific user-assigned identity's client ID if you'd rather use one
of those instead.

## 2. Key Vault RBAC (`keyVaultReference` source only)

That identity needs **"Key Vault Secrets User"** (or, on an access-policy vault, **Get + List**
secret permissions) on the bot's Key Vault, so the service can read the linked certificate secret.
**The deployment can grant this for you:** set `"keyVaultIdentity": "system"` (or `identityName`
for a user-assigned identity) on the service's entry in `apim.settings.json`, plus `keyVaults` for
a vault dedicated to it. See [`access.md`](access.md#auto-configure-add-to-deployment) and
[Target → Key Vault Access](../key-vault-access.md).

## 3. Custom Domain DNS

API Management only accepts a custom hostname (e.g. `api.contoso.com`) once a CNAME from it to
the service's own default hostname exists: `<service-name>.azure-api.net` for the Gateway, or
the matching `portal.`/`management.`/`scm.`/`developer.` host for the other endpoints.
Otherwise it rejects the update with `CustomHostnameOwnershipCheckFailed`.

**The bot creates this CNAME itself** the first time it binds the hostname, when the hostname's
DNS zone is one it manages (see [DNS Zones](../dns-zones/README.md)) through a provider that
supports record creation, such as Azure DNS. Create it by hand instead when:

- the zone isn't managed by the bot, or its DNS provider can't create records
- the hostname is the zone apex (`contoso.com`) or a wildcard (`*.contoso.com`), because neither
  can be a CNAME
- the endpoint is the self-hosted gateway configuration API, which has no default hostname to
  point at

If you use the **`pfx`** certificate source instead, steps 1 and 2 are skipped entirely — the
service never talks to Key Vault itself in that mode. Step 3 still applies.

Once these are in place, continue to [`access.md`](access.md) to grant the bot's own identity
access to the service.

## See Also

- [Setup Guide](README.md) — how API Management distribution works
- [Setup Guides Index](../README.md) — all distribution targets
