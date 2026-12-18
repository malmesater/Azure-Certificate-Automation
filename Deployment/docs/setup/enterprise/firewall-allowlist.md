# Enterprise Mode — Outbound Firewall Allowlist

With `network.routeAllTrafficThroughVnet` left at its default (`true` — see
[`enterprise.settings.json`](../../../settings/templates/enterprise.settings.example.json)), the Function App's
`vnetRouteAllEnabled` setting routes **every** outbound connection through the integration subnet,
which means every outbound connection is now subject to whatever route table and firewall the
platform team put on that subnet — typically forced tunnelling to a hub Azure Firewall in an
Enterprise Scale landing zone.

This page lists what the bot actually calls outbound, split into what needs a real firewall rule
and what doesn't.

## What does NOT need a firewall rule

Once the five private endpoints from [step 20.3](README.md) exist, traffic to these destinations
never leaves the VNet — it goes over Private Link, which bypasses the firewall entirely (there is
nothing to allow or deny; the traffic is not routed through the firewall's egress path at all):

- The bot's own Key Vault (`<vault-name>.vault.azure.net`)
- The bot's own storage account (`<account-name>.blob/queue/table.core.windows.net`)
- The bot's own Function App, for any internal/management traffic that resolves through the
  private endpoint

If any of these show up as blocked in firewall logs, the private DNS zone isn't resolving the
hostname to the private IP — see [Verifying](README.md#verifying) in the main Enterprise page.

## What DOES need a firewall rule

Everything below is a genuine outbound call to a destination outside the VNet.

### Certificate issuance (ACME)

| Destination | Purpose | Notes |
| --- | --- | --- |
| Your configured ACME endpoint | Certificate issuance/renewal (RFC 8555) | Whatever `AutoCert__Endpoint` points at — Let's Encrypt (`acme-v02.api.letsencrypt.org`) by default, or another ACME v2 CA (GlobalSign Atlas, Google Trust Services, SSL.com, ZeroSSL, DigiCert, Telia CA-Service — see the Settings page's CA presets) |
| The ACME CA's OCSP/CRL responders | Revocation checking during the TLS handshake to the ACME endpoint itself | Varies by CA; usually covered once the ACME endpoint's own domain is allowed, since these typically share a parent domain |

If an Azure Firewall FQDN tag doesn't exist for your CA (there is no built-in one for Let's
Encrypt), add its hostname as an explicit application rule.

### DNS-01 challenge propagation checks

The bot polls DNS directly to confirm a `_acme-challenge` TXT record has propagated before telling
the ACME CA to validate it. Which resolver it queries depends on
`AutoCert__UseSystemNameServer`:

| Setting | Resolver used | Firewall rule needed |
| --- | --- | --- |
| Unset / `false` (default) | Google Public DNS — `8.8.8.8` and `8.8.4.4`, UDP/TCP port 53 | Allow outbound port 53 to those two IPs specifically (or Google's DNS service more broadly) |
| `true` | Whatever DNS server(s) are configured on the integration subnet / VNet | Usually already allowed if it's your own internal resolver, but confirm — this becomes an internal hop rather than an internet egress rule |

Behind a firewall that blocks arbitrary outbound port 53 (a common baseline), the default setting
causes DNS-01 propagation checks to hang or time out with no useful error in the app's own logs —
it looks like a stuck renewal, not a network problem. **Decide this deliberately** rather than
discovering it during your first certificate issuance in Enterprise mode: either allow the two
Google Public DNS IPs on port 53, or set `AutoCert__UseSystemNameServer` to `true` and
confirm your internal resolver can actually answer public DNS queries for the domains you're
issuing certificates for (some internal resolvers only serve internal zones).

### Microsoft Graph

| Destination | Purpose |
| --- | --- |
| `graph.microsoft.com` | Entra ID credential rotation (App Registration / Enterprise Application secret & certificate rotation), directory sync, and — if configured — sending e-mail notifications via `EmailProvider.Graph`'s `sendMail` |

Azure Firewall's built-in `AzureActiveDirectory` FQDN tag or `AzureActiveDirectory` service tag
(on an NSG, if you're filtering at the subnet instead of a central firewall) covers this along
with related Entra endpoints.

### Azure Resource Manager

| Destination | Purpose |
| --- | --- |
| `management.azure.com` | Certificate distribution to Azure PaaS targets (App Service, Front Door/CDN, Application Gateway, Virtual Machines) via `ArmClient`, and Arc/VM `runCommand` invocations |

Azure Firewall's built-in `AzureResourceManager` FQDN tag, or the `AzureResourceManager` service
tag on an NSG.

### Your DNS provider's API (non-Azure providers only)

Only relevant if the configured DNS provider is NOT Azure DNS / Azure Private DNS (those go over
Graph/ARM already covered above, or over the private endpoints if applicable). Each provider has
its own API host — allow whichever one your Settings page has configured:

| Provider | Typical API host |
| --- | --- |
| Cloudflare | `api.cloudflare.com` |
| Amazon Route 53 | `route53.amazonaws.com` |
| GoDaddy | `api.godaddy.com` |
| Google Cloud DNS | `dns.googleapis.com` |
| Akamai Edge DNS | your Akamai host (`*.luna.akamaiapis.net` or similar, tenant-specific) |
| DNSMadeEasy, Gandi, IONOS, OVH, PowerDNS, Regfish, TransIP, United Domains, Custom DNS | provider-specific — see [`docs/setup/dns-zones/dns-providers.md`](../dns-zones/dns-providers.md) |

### Notification channels (all optional, only if configured)

The bot has three independent notification channels, each optional and each with its
own destination:

| Channel | Destination | Notes |
| --- | --- | --- |
| Webhook (Slack / Teams / Generic) | Whatever URL the Settings page's "Notifications" panel has configured | User-specific — typically `hooks.slack.com` or `*.webhook.office.com` |
| Service desk ticketing | The base URL of every service desk configured in the Settings page's "Service desk tickets" panel — Jira Service Management, Zendesk, Freshservice, Freshdesk, TOPdesk, ServiceNow, Zammad or a custom REST endpoint | Tenant-specific hostname, one per configured service desk |
| E-mail | `graph.microsoft.com` (already covered above) if `EmailProvider.Graph`, or your SMTP relay host/port if `EmailProvider.Smtp` | SMTP typically needs port 587 (STARTTLS) outbound to your relay |

### Release checks

| Destination | Purpose |
| --- | --- |
| `api.github.com` (`release.source` `github`) | `Services/UpdateCheckService.cs` checks the latest GitHub Release once a day |
| `github.com`, `release-assets.githubusercontent.com`, `objects.githubusercontent.com` (`release.source` `github`) | Downloading the release package — by the **Deploy to Azure (Enterprise)** button and by `Update.ps1`. GitHub redirects release downloads from `github.com` to one of the other two hosts |
| The release storage account from `Deployment/settings/release.settings.json` (`<account>.blob.core.windows.net`, `release.source` `storage`) | The same check against your own release storage |

The release storage account is a *different* storage account than the bot's own (which is reachable via private
endpoint) — it's the shared account `Development/Release.ps1` publishes versioned build packages to,
and it stays public unless your organisation has separately locked it down. If it has its own
private endpoint in a network you're peered with, this rule isn't needed either.

## Summary table (for a quick firewall rule pass)

| FQDN / Service Tag | Port | Why |
| --- | --- | --- |
| Your ACME CA's endpoint | 443 | Certificate issuance |
| `8.8.8.8`, `8.8.4.4` (or your internal resolver) | 53 | DNS-01 propagation checks |
| `graph.microsoft.com` / `AzureActiveDirectory` tag | 443 | Entra credential rotation, directory sync, optional Graph e-mail |
| `management.azure.com` / `AzureResourceManager` tag | 443 | Certificate distribution to Azure PaaS/VM targets |
| Your DNS provider's API (if non-Azure) | 443 | DNS-01 record management |
| Your webhook / service desk / SMTP endpoints (if configured) | 443 (or 587 for SMTP) | Notifications |
| `api.github.com`, or your release storage account | 443 | Update checks |
| `github.com`, `release-assets.githubusercontent.com`, `objects.githubusercontent.com` (GitHub releases only) | 443 | Deploying and updating from GitHub Releases |

## See also

- [Enterprise Deployment Mode](README.md) — the main setup and reference page
- [`docs/setup/dns-zones/dns-providers.md`](../dns-zones/dns-providers.md) — full credential and endpoint reference for every supported DNS provider
- [`docs/features/notifications/README.md`](../../features/notifications/README.md) — webhook/service desk/e-mail configuration
