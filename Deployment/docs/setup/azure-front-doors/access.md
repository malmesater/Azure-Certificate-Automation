# Front Door / CDN Profiles — Access & Permissions

**Distribution target:** `azure.front-door`

## Required Role and Scope

| Role | Scope | Why |
| --- | --- | --- |
| **CDN Profile Contributor** | Profile itself | Create and manage `Microsoft.Cdn/profiles/secrets` and `Microsoft.Cdn/profiles/customDomains` (true ARM children of the profile) |
| **Key Vault Secrets User**, granted to Front Door itself (`Microsoft.AzureFrontDoor-Cdn`) | Bot's Key Vault, plus the vaults in the profiles' `keyVaults` | Front Door reads the customer certificate from Key Vault itself. Granted by `Deploy.ps1`, see below |

**Note:** unlike App Service (where roles are scoped to the resource group), this is scoped to the
**profile itself**, because the resources being created are true children of the profile, not
siblings.

## Auto-Configure: Add to Deployment

Add your Front Door profiles to
[`Deployment/settings/resources/frontdoor.settings.json`](../../../settings/templates/resources/frontdoor.settings.example.json):

```json
"frontDoorProfiles": [
  { "resourceGroup": "rg-edge", "name": "my-profile" },
  { "resourceGroup": "rg-edge", "name": "my-other-profile" }
]
```

Then redeploy. The Bicep deployment automatically grants `CDN Profile Contributor` on each
profile.

## Front Door → Key Vault

Front Door Standard/Premium reads customer certificates from Key Vault through a Microsoft service
principal, **Microsoft.AzureFrontDoor-Cdn** (app id `205478c0-bd83-4e1b-a9d6-db63a3e1e1c8`), not
through the bot. [`Deployment/Deploy.ps1`](../../../Deploy.ps1) grants it **Key Vault Secrets User**
on every deployment that has `frontDoorProfiles` configured: on the bot's own vault, plus any
`managedKeyVaults` vault listed in a profile's `keyVaults`
(`{ "resourceGroup": "rg-edge", "name": "my-profile", "keyVaults": ["kv-edge"] }`). It checks
first, so an existing grant is left alone.

That service principal doesn't exist in a tenant until Front Door has been registered there once.
`Deploy.ps1` registers it (`az ad sp create --id 205478c0-bd83-4e1b-a9d6-db63a3e1e1c8`) when it's
missing. If your account isn't allowed to register it, the script prints the commands as a warning
and continues. In that case, ask an Entra administrator to run them:

```powershell
az ad sp create --id 205478c0-bd83-4e1b-a9d6-db63a3e1e1c8
$frontDoorObjectId = az ad sp show --id 205478c0-bd83-4e1b-a9d6-db63a3e1e1c8 --query id -o tsv
az role assignment create --assignee-object-id $frontDoorObjectId --assignee-principal-type ServicePrincipal --role "Key Vault Secrets User" --scope <bot-keyvault-resource-id>
```

One service principal serves every Front Door profile in the tenant, so it gets the union of all
profiles' `keyVaults`. Other target types still can't read those vaults. See
[Target → Key Vault Access](../key-vault-access.md).

> ⚠️ **Choose one path per resource: Auto-Configure or the manual grant below, not both.** A role
> granted here by hand makes a later deployment fail with `RoleAssignmentExists` once the same
> resource is added to the settings file. To switch to Auto-Configure, delete the manual
> assignment and then redeploy. See
> [Deploy fails with "RoleAssignmentExists"](../../troubleshooting/README.md#deploy-fails-with-roleassignmentexists).

## Manual Grant (CLI)

```powershell
$botPrincipalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

az role assignment create `
  --assignee-object-id $botPrincipalId `
  --assignee-principal-type ServicePrincipal `
  --role "CDN Profile Contributor" `
  --scope /subscriptions/<sub>/resourceGroups/rg-edge/providers/Microsoft.Cdn/profiles/my-profile
```

## Verify Your Setup

```powershell
$botPrincipalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

az role assignment list `
  --scope /subscriptions/<sub>/resourceGroups/rg-edge/providers/Microsoft.Cdn/profiles/my-profile `
  --query "[?principalId=='$botPrincipalId']"
```

You should see a `CDN Profile Contributor` assignment.

## Note on Role GUID

The "CDN Profile Contributor" role GUID baked into
[`Deployment/infrastructure/bot/modules/frontdoor_rbac.bicep`](../../../infrastructure/bot/modules/frontdoor_rbac.bicep) was
recalled from documentation, not verified against a live subscription. If the automatic grant ever
fails to resolve, confirm the exact name/GUID before assuming the manual command above is wrong:

```powershell
az role definition list --name "CDN Profile Contributor"
```

## Next Step

Continue to [`configuration.md`](configuration.md) to register the target in the web UI.
