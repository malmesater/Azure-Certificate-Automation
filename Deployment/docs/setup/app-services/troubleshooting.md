# App Service Sites — Troubleshooting

| Issue | Solution |
| --- | --- |
| **Distribution fails with "Permission denied"** | Grant the bot `Contributor`-equivalent roles on the App Service — see [`access.md`](access.md) |
| **Distribution shows "Resource not found"** | Verify the App Service name and resource group in the Automation page match `Deployment/settings/default.settings.json` |
| **Auto-bind fails** | Verify the Azure DNS zone exists and the bot has `DNS Zone Contributor` on it — see [DNS Zones](../dns-zones/README.md) |
| **Certificate not appearing** | Check Application Insights logs; verify both RBAC roles from [`access.md`](access.md) are present |
| **Apex/root domain won't auto-bind** | Expected — manually bind it once in App Service → Custom domains, then distribution keeps the SSL binding up to date |

## See Also

- [Setup Guides Index](../README.md) — general troubleshooting for permissions issues
- [Troubleshooting](../../troubleshooting/README.md) — repo-wide troubleshooting guide
