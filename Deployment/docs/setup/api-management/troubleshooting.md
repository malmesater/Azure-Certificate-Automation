# API Management — Troubleshooting

| Issue | Solution |
| --- | --- |
| **Distribution fails with "no managed identity assigned"** | Enable a system- or user-assigned managed identity on the service (Azure Portal → Managed identities), or switch the target's certificate source to `pfx` to skip this requirement entirely |
| **Distribution fails with "Permission denied" / "not authorized"** | Grant the bot `API Management Service Contributor` on the service — see [`access.md`](access.md). If the service is listed in `Deployment/settings/resources/apim.settings.json`, confirm `Deployment/Deploy.ps1` actually ran after adding it |
| **Distribution fails with `CustomHostnameOwnershipCheckFailed` ("A CNAME record pointing from … to …azure-api.net was not found")** | The bot creates that CNAME itself on first bind (1.1.0+), but only when the hostname's zone is one it manages through a DNS provider that can create records. Look for an `auto-bind-<hostname>` step in the run. If it's missing, check the Application Insights log line "Automatic DNS binding skipped" for the reason, or create the CNAME named in the error by hand. See [Requirements](requirements.md#3-custom-domain-dns) |
| **Distribution fails with "Service not found"** | Verify the API Management service name and resource group in the Automation page |
| **A single distribution attempt takes 15+ minutes, or up to ~80** | Expected when a PATCH is actually issued (first bind, a changed binding, or every rotation on the `pfx` source) — this is API Management's own infrastructure-update time, not a bot issue. Traffic keeps serving throughout; only other infrastructure changes (scaling, VNet config, etc.) are blocked meanwhile |
| **Certificate not updating after renewal (`keyVaultReference` source)** | This is expected to be silent on the bot's side — a routine rotation intentionally skips the PATCH and lets API Management sync the new Key Vault secret version on its own (documented as up to 1-2 days). If it's been longer than that, use the service's **Custom domains → Sync certificates** action in the Portal to force it, then check Application Insights logs and verify the service's identity still has "Key Vault Secrets User" on the certificate's Key Vault |
| **`pfx` source: distribution fails reading the certificate** | This is a Key Vault read failure on the bot's own vault, not a service-side permission issue — verify the bot's own Key Vault Certificates/Secrets Officer role hasn't been removed |
| **Distribution shows "Skipped" every time** | Expected behavior for the `keyVaultReference` source once the binding is up to date — see [`README.md`](README.md) for why forcing a sync isn't the default |

## See Also

- [Setup Guides Index](../README.md) — general troubleshooting for permissions issues
- [Troubleshooting](../../troubleshooting/README.md) — repo-wide troubleshooting guide
