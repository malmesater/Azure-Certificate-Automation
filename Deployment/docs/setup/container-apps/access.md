# Container Apps — Access & Permissions

**Distribution target:** `azure.container-apps`

Three separate role grants, because a target spans two ARM resources plus (for the
`keyVaultReference` source) the environment's own outbound access to Key Vault:

| Direction | Role | Scope | Why |
| --- | --- | --- | --- |
| **Bot → Container App** | Contributor | The app itself | PATCH `configuration.ingress.customDomains` |
| **Bot → Managed Environment** | Container Apps ManagedEnvironments Contributor | The environment itself | Create/update the environment's `certificates` child resource |
| **Environment → Key Vault** (`keyVaultReference` source only) | Key Vault Secrets User | Bot's Key Vault, plus the vaults in the app's own `keyVaults` | Lets the environment read the certificate secret with its own identity — **automatable** via `keyVaultIdentity`/`identityName` (see below); otherwise manual, one-time |

**Note on the first grant:** Azure's own built-in **"Container Apps Contributor"** role does *not*
cover this, despite its name. Verified against a live subscription
(`az role definition list --name "Container Apps Contributor"`): its action list is entirely
`Microsoft.App/containerApps/*/read`, `*/write`, `*/delete`, `*/action` — a wildcard in the
*middle* of the action string, which only matches a **child** operation of the app (e.g.
`containerApps/revisions/write`), not the bare `Microsoft.App/containerApps/write` operation
itself (confirmed as its own distinct string via `az provider operation show --namespace
Microsoft.App`) that a `configuration.ingress.customDomains` update needs. No narrower built-in
role covers it, so this deployment falls back to generic **Contributor**, scoped to just the one
app resource to keep the blast radius small.

## Auto-Configure: Add to Deployment

Add your Container Apps to
[`Deployment/settings/resources/containerapps.settings.json`](../../../settings/templates/resources/containerapps.settings.example.json):

```json
"containerApps": [
  { "resourceGroup": "rg-apps", "name": "my-app", "environmentName": "my-environment",
    "keyVaultIdentity": "system", "keyVaults": ["kv-apps"] }
]
```

Add `environmentResourceGroup`/`environmentSubscriptionId` only if the Managed Environment lives
in a different resource group/subscription than the app itself. Then redeploy — this grants the
first two roles above automatically (see `Deployment/infrastructure/bot/modules/containerapp_rbac.bicep` and
`containerapp_environment_rbac.bicep`).

The third ("Environment → Key Vault") is granted when you say which identity the **environment**
reads Key Vault with: `"keyVaultIdentity": "system"` for its system-assigned identity, or
`identityName` for a user-assigned one (`identityResourceGroup`/`identitySubscriptionId` default to
the environment's). The identity must already be enabled on the environment; see
[Requirements](requirements.md). It gets **Key Vault Secrets User** on the bot's own vault, plus
only the `managedKeyVaults` vaults in `keyVaults`. Several apps on one environment share that
grant. See [Target → Key Vault Access](../key-vault-access.md) for the full rule. Leave the identity
fields out for the `pfx` certificate source, or to grant it manually below.

> ⚠️ **Choose one path per resource: Auto-Configure or the manual grant below, not both.** A role
> granted here by hand makes a later deployment fail with `RoleAssignmentExists` once the same
> resource is added to the settings file. To switch to Auto-Configure, delete the manual
> assignment and then redeploy. See
> [Deploy fails with "RoleAssignmentExists"](../../troubleshooting/README.md#deploy-fails-with-roleassignmentexists).

## Manual Grants (CLI)

### Bot → Container App

```powershell
$botPrincipalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

az role assignment create `
  --assignee-object-id $botPrincipalId `
  --assignee-principal-type ServicePrincipal `
  --role "Contributor" `
  --scope /subscriptions/<sub>/resourceGroups/rg-apps/providers/Microsoft.App/containerApps/my-app
```

### Bot → Managed Environment

```powershell
az role assignment create `
  --assignee-object-id $botPrincipalId `
  --assignee-principal-type ServicePrincipal `
  --role "Container Apps ManagedEnvironments Contributor" `
  --scope /subscriptions/<sub>/resourceGroups/rg-apps/providers/Microsoft.App/managedEnvironments/my-environment
```

### Environment → Key Vault (manual fallback — prefer `keyVaultIdentity`/`identityName` above)

Only for apps without an identity field in `containerapps.settings.json`, or for vaults the bot
doesn't manage. Skipped entirely for the `pfx` certificate source.

```powershell
$identityPrincipalId = az containerapp env show --name my-environment --resource-group rg-apps --query "identity.principalId" -o tsv

az role assignment create `
  --assignee-object-id $identityPrincipalId `
  --assignee-principal-type ServicePrincipal `
  --role "Key Vault Secrets User" `
  --scope <bot-keyvault-resource-id>
```

## Verify Your Setup

```powershell
$botPrincipalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

az role assignment list --scope /subscriptions/<sub>/resourceGroups/rg-apps/providers/Microsoft.App/containerApps/my-app --query "[?principalId=='$botPrincipalId']"
az role assignment list --scope /subscriptions/<sub>/resourceGroups/rg-apps/providers/Microsoft.App/managedEnvironments/my-environment --query "[?principalId=='$botPrincipalId']"
```

## Next Step

Continue to [`configuration.md`](configuration.md) to register the target in the web UI.
