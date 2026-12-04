# Container Apps — Troubleshooting

Same general issues as [App Services](../app-services/troubleshooting.md), plus:

| Issue | Solution |
| --- | --- |
| **"Container App has no ingress configured"** | Enable ingress on the app first — see [Requirements](requirements.md) |
| **"Failed to fetch Managed Environment"** | Verify `environmentName` (and `environmentResourceGroup`, if the environment lives elsewhere) |
| **Distribution fails with "Permission denied" on the app** | Grant the bot **Contributor** on the app itself — see [`access.md`](access.md). Note: Azure's built-in "Container Apps Contributor" role does *not* cover this, despite its name — see `access.md`'s note |
| **Distribution fails with "Permission denied" on the environment/certificate** | Grant the bot **Container Apps ManagedEnvironments Contributor** on the environment — see [`access.md`](access.md) |
| **Certificate uploaded but domain still shows the old one** | With `keyVaultReference`, Azure syncs new Key Vault secret versions on its own — this is not immediate. With `pfx`, check the environment certificate resource's thumbprint directly (Portal: environment → Certificates) |
| **"has no managed identity" / Key Vault read failures (`keyVaultReference` source)** | Grant the environment's own identity "Key Vault Secrets User" on the certificate's Key Vault — see [Requirements](requirements.md) and [`access.md`](access.md) |

## See Also

- [Setup Guides Index](../README.md) — general troubleshooting for permissions issues
- [Troubleshooting](../../troubleshooting/README.md) — repo-wide troubleshooting guide
