# App Service Sites — Requirements

One-time, manual prerequisites on the App Service site itself — things this deployment cannot
automate, because they require authority over infrastructure this deployment doesn't own (a
plan tier, SSL bindings, DNS, and so on). Complete this page **before** registering the site on
the web UI's Automation page.

This is the mirror image of [`access.md`](access.md): `access.md` covers what the **bot's**
identity needs (which this deployment largely automates via `Deployment/settings/*.json`); this
page covers what the **site itself** needs, which it never can.

## 1. App Service Plan Tier

**Minimum requirement:** the App Service Plan must be **Basic tier or higher**.

Free/Shared plans don't support SNI SSL bindings — a target on one of these plans will show a
failed distribution with Azure's own error message.

## 2. Custom Domains

Ensure custom domains are already added to the site's SSL bindings (via Azure Portal or CLI). The
bot updates existing bindings and can auto-bind additional subdomains, but the site must have an
App Service Plan first — the certificate is linked to the plan, not the site directly.

## 3. DNS

If you want auto-bind for subdomains, DNS must be configured to point CNAME records at the site,
in an Azure DNS zone the bot has access to (see [DNS Zones](../dns-zones/README.md)).

Once these are in place, continue to [`access.md`](access.md) to grant the bot the roles it needs.

## See Also

- [Setup Guide](README.md) — how App Service distribution works
- [Setup Guides Index](../README.md) — all distribution targets
