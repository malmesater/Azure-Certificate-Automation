# Front Door and CDN Profiles — Requirements

One-time, manual prerequisites on the Front Door/CDN profile itself — things this deployment
cannot automate, because they require authority over infrastructure this deployment doesn't own
(tier, custom domain creation, routes, and so on). Complete this page **before** registering the
profile on the web UI's Automation page.

This is the mirror image of [`access.md`](access.md): `access.md` covers what the **bot's**
identity needs (which this deployment largely automates via `Deployment/settings/*.json`); this
page covers what the **profile itself** needs, which it never can.

## 1. Tier

Front Door Premium or Standard tier is required.

## 2. Custom Domain

A custom domain must already be created on the profile (it can exist without a certificate yet).

## 3. Endpoints and Routes

The profile must have endpoints and routes configured — these are required for domain
association. Note the **endpoint name** (Front Door → Origins) and **route name** (Front Door →
Routes) before registering the target; the Automation page asks for both explicitly.

Fronting an Azure Storage static website? See
[`storage-static-websites.md`](storage-static-websites.md) for that specific origin/route setup —
Storage doesn't accept a TLS certificate on its own, with or without this bot.

Once these are in place, continue to [`access.md`](access.md) to grant the bot the roles it needs.

## See Also

- [Setup Guide](README.md) — how Front Door / CDN distribution works
- [Setup Guides Index](../README.md) — all distribution targets
