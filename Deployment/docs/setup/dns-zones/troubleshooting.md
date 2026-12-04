# DNS Zones & Providers — Troubleshooting

| Issue | Solution |
| --- | --- |
| **"Provider not supported"** | Check the provider name matches exactly (case-sensitive) — see the dropdown in the web UI for exact names |
| **"Authorization failed" / "Invalid credentials"** | Verify credentials are correct; for key/token-based auth, try regenerating fresh credentials; check the provider's API rate limits |
| **"Zone not found" or "Domain not accessible"** | Verify the domain is registered with the provider and the DNS zone exists; some providers require zone creation first; check the domain isn't in a reseller account needing different credentials |
| **"Rate limited"** | Wait a few minutes before retrying; use the staging ACME endpoint for testing; check the provider's rate-limit documentation |
| **Azure DNS: "Zone not found"** | Verify the zone exists: `az network dns zone list --resource-group <rg>` |
| **Azure DNS: "Access denied"** | Verify the bot has `DNS Zone Contributor` on the zone — see [`azure-dns.md`](azure-dns.md) |
| **Certificate issuance fails with "Access Denied"** | The bot can't create the `_acme-challenge` TXT record — check the DNS zone is registered and, for Azure DNS, that RBAC is granted |

## See Also

- [Setup Guides Index](../README.md) — general troubleshooting for permissions issues
- [ACME Client](../../../../Development/docs/applications/acme-client.md) — how DNS-01 challenges work (internal)
- [Troubleshooting](../../troubleshooting/README.md) — repo-wide troubleshooting guide
