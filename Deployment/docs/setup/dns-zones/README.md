# DNS Zones & Providers — Setup Guide

The bot needs DNS access to prove domain ownership during certificate renewal (ACME DNS-01
challenges), and — for App Service / Front Door auto-bind — to create CNAME and verification
records.

Azure Certificate Automation supports 15+ DNS providers. You can configure multiple
*different* provider types side by side (e.g. Azure DNS for one zone and Cloudflare for another) —
each certificate picks its provider individually when issued.

| Provider | Setup Difficulty | Access Method |
| --- | --- | --- |
| [Azure DNS](azure-dns.md) | Easy | Azure RBAC — see [`azure-dns.md`](azure-dns.md) |
| [Azure Private DNS](azure-dns.md#azure-private-dns) | Easy | Azure RBAC — same as Azure DNS |
| Cloudflare, Route 53, GoDaddy, OVH, Gandi, DNS Made Easy, PowerDNS, Akamai Edge DNS, TransIP, United Domains, Regfish, Ionos, Custom DNS (webhook) | Easy–Hard | API key/token entered in the web UI — see [`dns-providers.md`](dns-providers.md) |

Non-Azure providers don't use Azure RBAC at all — there's nothing to grant in Azure, and nothing
to add to `Deployment/settings/default.settings.json`, for those.

## In This Guide

- [`azure-dns.md`](azure-dns.md) — RBAC setup for Azure DNS / Azure Private DNS zones
- [`dns-providers.md`](dns-providers.md) — credential setup for all ~13 non-Azure providers
- [`troubleshooting.md`](troubleshooting.md) — common issues

## See Also

- [ACME Client](../../../../Development/docs/applications/acme-client.md) — how DNS-01 challenges work
- [Setup Guides Index](../README.md) — all distribution targets
