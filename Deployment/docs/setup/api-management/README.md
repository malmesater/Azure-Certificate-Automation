# API Management — Setup Guide

Push renewed certificates onto an Azure API Management custom domain's hostname configuration.

**Distribution target type:** `azure.api-management`
**Transport:** Azure Resource Manager API
**Auto-bind:** Yes, for the DNS record — on first bind the bot creates the CNAME from your hostname to the service's default hostname when the hostname's zone is one it manages (see [Requirements](requirements.md#3-custom-domain-dns)). You still choose the hostname.

## Why This One's Different

Applying a `hostnameConfigurations` change is a **service infrastructure operation** on API
Management — Microsoft's own docs warn it can take 15 minutes or longer (observed up to ~80
minutes in practice), and while it's in progress **no other infrastructure change** (scaling, VNet
configuration, availability zones, etc.) can be made on the service. Note this does **not** cause
gateway downtime and does **not** block API/product/policy/user configuration changes — only
other *infrastructure* changes.

The target's `certificateSource` parameter selects one of two mechanisms, and they behave very
differently against that constraint:

### `keyVaultReference` (default, recommended)

```
1. Certificate renewed/issued (~30 days before expiry)
   ↓
2. Distribution Engine checks the hostname configuration for this hostname
   ↓
3. Already references the current (versionless) Key Vault secret + identity + flags?
   → Skip entirely. No ARM operation, no infrastructure lockout.
   ↓
4. Otherwise (first bind, or something actually changed): PATCH the service
   ↓
5. API Management syncs the new certificate version from Key Vault on its own —
   Microsoft's docs describe this as automatic, no customer action needed, up to 1-2 days
```

Because renewal runs ~30 days before expiry, that up-to-1-2-day sync lag is never a concern — and
on a routine rotation, this distributor does **nothing at all**: no PATCH, no infrastructure
lockout. The lockout is only paid once, at first-time bind (or if you actually change the
hostname's identity/flags later). Requires a system- or user-assigned managed identity on the
service — see [Requirements](requirements.md).

### `pfx`

The bot reads the raw PFX bytes directly from its own Key Vault and embeds them into the hostname
configuration's `encodedCertificate`/`certificatePassword` fields via ARM, instead of linking by
reference:

```
1. Certificate renewed/issued
   ↓
2. Distribution Engine reads the certificate's PFX from the bot's own Key Vault
   ↓
3. Compares the certificate's thumbprint against what's already applied
   - Already up to date? Skip — no PATCH issued.
   ↓
4. Generates a fresh random password (in memory only, never persisted) and embeds
   the certificate + password directly into the hostname configuration entry
   ↓
5. PATCHes the service with the new certificate data
```

Unlike Application Gateway, API Management has **no separate certificate sub-resource** —
`hostnameConfigurations` is inline on the service resource — so this source pays the full
infrastructure-lockout PATCH on **every single rotation**, not just the first bind. No
service-side managed identity or Key Vault RBAC grant is needed at all. Prefer
`keyVaultReference` unless the service genuinely cannot be granted an identity with Key Vault
access.

## In This Guide

- [Requirements](requirements.md) — one-time prerequisites on the service itself
- [`access.md`](access.md) — RBAC roles and how to grant them
- [`configuration.md`](configuration.md) — registering the target in the web UI, and verifying it worked
- [`troubleshooting.md`](troubleshooting.md) — common issues

## See Also

- [Distribution Engine](../../../../Development/docs/applications/distribution-engine.md) — how distribution works across all targets
- [Setup Guides Index](../README.md) — all distribution targets
