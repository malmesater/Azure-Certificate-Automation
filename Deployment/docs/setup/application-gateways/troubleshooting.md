# Application Gateways — Troubleshooting

| Issue | Solution |
| --- | --- |
| **Distribution fails with "no user-assigned managed identity"** | Attach a user-assigned managed identity to the gateway (Azure Portal → Identity settings), or switch the target's certificate source to `pfx` to skip this requirement entirely |
| **Distribution fails with "Permission denied"** | Grant the bot `Network Contributor` on the Application Gateway — see [`access.md`](access.md) |
| **Distribution fails with 409 `ApplicationGatewayInsufficientPermissionOnSubnet`** | The bot's identity is missing "join" permission on the gateway's subnet — add `vnetName`/`subnetName` to that gateway's entry in `Deployment/settings/resources/appgw.settings.json` and redeploy, or grant it manually (see [`access.md`](access.md)) |
| **Distribution fails with "Gateway not found"** | Verify the Application Gateway name and resource group in the Automation page |
| **Certificate not being served** | Verify an HTTPS listener exists and references the SSL certificate name; check the listener's host names match the certificate's DNS names |
| **Distribution shows "No listener found" warning** | Non-blocking, but indicates the HTTPS listener's host names don't match the certificate's DNS names — verify listener configuration |
| **Certificate not updating after renewal (`keyVaultReference` source)** | Check Application Insights logs; manually trigger redistribution; verify the gateway's user-assigned identity still has "Key Vault Secrets User" on the certificate's Key Vault |
| **Distribution fails with `ApplicationGatewayKeyVaultSecretException` ("Problem occured while accessing and validating KeyVault Secrets…"), and ALL of the gateway's SSL certificates show `provisioningState: Failed`** | The gateway's own identity can't read at least one linked secret. One unreadable secret fails the whole PUT, including certificates from other vaults. Usually the gateway already used certificates from its own vault, and the bot just linked its first one from the bot's vault. List the linked vaults with `az network application-gateway show -g <rg> -n <gateway> --query "sslCertificates[].keyVaultSecretId"`, then check that the gateway's identity has "Key Vault Secrets User" on **each** of them. Set `identityName` in `appgw.settings.json` and redeploy to grant it on the bot's vaults; vaults the bot doesn't manage still need a manual grant. See [`access.md`](access.md#auto-configure-add-to-deployment) |
| **`pfx` source: distribution fails reading the certificate** | This is a Key Vault read failure on the bot's own vault, not a gateway-side permission issue — verify the bot's own Key Vault Certificates/Secrets Officer role hasn't been removed |
| **Distribution fails with `LinkedAuthorizationFailed` / "does not have permission to perform action(s) `Microsoft.ManagedIdentity/userAssignedIdentities/assign/action` on the linked scope(s)"** | Only happens once the gateway has a user-assigned identity attached (`keyVaultReference` source). Set `identityName` on that gateway's entry in `Deployment/settings/resources/appgw.settings.json` and redeploy to grant `Managed Identity Operator` automatically, or grant it manually — see [`access.md`](access.md#auto-configure-add-to-deployment) |

## See Also

- [Setup Guides Index](../README.md) — general troubleshooting for permissions issues
- [Troubleshooting](../../troubleshooting/README.md) — repo-wide troubleshooting guide
