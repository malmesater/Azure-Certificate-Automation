# API Management — Access & Permissions

**Distribution target:** `azure.api-management`

Two separate role grants run in **different directions**:

| Direction | Role | Scope | Why |
| --- | --- | --- | --- |
| **Bot → Service** | API Management Service Contributor | The API Management service itself | Read/PATCH the service's hostname configurations |
| **Service → Key Vault** (`keyVaultReference` source only) | Key Vault Secrets User | Bot's Key Vault, plus the vaults in the service's own `keyVaults` | Lets the service read the certificate secret with its own identity — **automatable** via `keyVaultIdentity`/`identityName` (see below); otherwise manual, one-time |

## Auto-Configure: Add to Deployment

Add your API Management services to
[`Deployment/settings/resources/apim.settings.json`](../../../settings/templates/resources/apim.settings.example.json):

```json
"apiManagementServices": [
  { "resourceGroup": "rg-apis", "name": "my-apim", "keyVaultIdentity": "system", "keyVaults": ["kv-apim"] },
  { "resourceGroup": "rg-apis", "name": "my-other-apim", "identityName": "id-apim-other" },
  { "resourceGroup": "rg-apis", "name": "my-pfx-apim" }
]
```

Then redeploy. This grants the bot's identity **API Management Service Contributor** on each
service, which is the "Bot → Service" direction.

For the "Service → Key Vault" direction, tell the deployment which identity the service reads Key
Vault with: `"keyVaultIdentity": "system"` for its system-assigned identity, or `identityName` for
a user-assigned one (`identityResourceGroup`/`identitySubscriptionId` only if it lives elsewhere).
The identity must already be enabled on the service; see [Requirements](requirements.md). That
identity then gets **Key Vault Secrets User** on the bot's own vault, plus only the
`managedKeyVaults` vaults listed in that service's `keyVaults`, such as a vault dedicated to it.
See [Target → Key Vault Access](../key-vault-access.md) for the full rule. Leave both identity
fields out (as on `my-pfx-apim`) for the `pfx` certificate source, or to grant it manually below.

> ⚠️ **Choose one path per resource: Auto-Configure or the manual grant below, not both.** A role
> granted here by hand makes a later deployment fail with `RoleAssignmentExists` once the same
> resource is added to the settings file. To switch to Auto-Configure, delete the manual
> assignment and then redeploy. See
> [Deploy fails with "RoleAssignmentExists"](../../troubleshooting/README.md#deploy-fails-with-roleassignmentexists).

## Manual Grants (CLI)

### Bot → Service

Only needed if you'd rather not add the service to `apim.settings.json` above.

```powershell
$botPrincipalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

az role assignment create `
  --assignee-object-id $botPrincipalId `
  --assignee-principal-type ServicePrincipal `
  --role "API Management Service Contributor" `
  --scope /subscriptions/<sub>/resourceGroups/rg-apis/providers/Microsoft.ApiManagement/service/my-apim
```

### Service → Key Vault (manual fallback — prefer `keyVaultIdentity`/`identityName` above)

Only for services without an identity field in `apim.settings.json`, or for vaults the bot doesn't
manage. Skipped entirely for the `pfx` certificate source.

```powershell
# System-assigned identity (default)
$identityPrincipalId = az apim show --resource-group rg-apis --name my-apim --query "identity.principalId" -o tsv

# User-assigned identity instead — swap the query above for:
# az identity show --ids <user-assigned-identity-resource-id> --query principalId -o tsv

az role assignment create `
  --assignee-object-id $identityPrincipalId `
  --assignee-principal-type ServicePrincipal `
  --role "Key Vault Secrets User" `
  --scope <bot-keyvault-resource-id>
```

Equivalently, in Azure Portal: bot's Key Vault → **Access Control (IAM)** → **Add role
assignment** → select **Key Vault Secrets User** → add the API Management service's
system-assigned identity (or user-assigned identity) as the member.

If the Key Vault uses the legacy access-policy permission model instead of RBAC, grant **Get** and
**List** secret permissions to the same identity under **Access policies** instead of IAM.

## Verify Your Setup

```powershell
$botPrincipalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

az role assignment list `
  --scope /subscriptions/<sub>/resourceGroups/rg-apis/providers/Microsoft.ApiManagement/service/my-apim `
  --query "[?principalId=='$botPrincipalId']"
```

You should see an `API Management Service Contributor` assignment. Repeat against the Key Vault's
resource ID (filtering by `identityObjectId`/`roleDefinitionName=='Key Vault Secrets User'`) for
the service → Key Vault grant.

## Next Step

Continue to [`configuration.md`](configuration.md) to register the target in the web UI.
