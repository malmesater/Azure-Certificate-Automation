# App Service Sites — Access & Permissions

**Distribution target:** `azure.app-service`

## Required Roles and Scope

| Role | Scope | Why |
| --- | --- | --- |
| **Website Contributor** | Site's resource group | Create the `Microsoft.Web/certificates` resource (sibling of the site) |
| **Web Plan Contributor** | Site's resource group | Link the certificate to the site's App Service Plan |

**Important:** both roles are scoped to the **resource group**, not just the site, because the
certificate resource is a sibling, not a child, of the site.

## Auto-Configure: Add to Deployment

Add your App Service sites to
[`Deployment/settings/default.settings.json`](../../../settings/templates/default.settings.example.json):

```json
"appServiceSites": [
  { "resourceGroup": "rg-sites", "name": "my-app" },
  { "resourceGroup": "rg-sites", "name": "my-other-app" }
]
```

Then redeploy. The Bicep deployment automatically grants both roles on each site's resource group.

> ⚠️ **Choose one path per resource: Auto-Configure or the manual grant below, not both.** A role
> granted here by hand makes a later deployment fail with `RoleAssignmentExists` once the same
> resource is added to the settings file. To switch to Auto-Configure, delete the manual
> assignment and then redeploy. See
> [Deploy fails with "RoleAssignmentExists"](../../troubleshooting/README.md#deploy-fails-with-roleassignmentexists).

## Manual Grants (CLI)

```powershell
# Get your bot's principal ID
$botPrincipalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

# The site's resource group ID
$siteResourceGroupId = "/subscriptions/<sub>/resourceGroups/rg-sites"

az role assignment create `
  --assignee-object-id $botPrincipalId `
  --assignee-principal-type ServicePrincipal `
  --role "Website Contributor" `
  --scope $siteResourceGroupId

az role assignment create `
  --assignee-object-id $botPrincipalId `
  --assignee-principal-type ServicePrincipal `
  --role "Web Plan Contributor" `
  --scope $siteResourceGroupId
```

## Extra One-Time Grant: App Service Resource Provider

The App Service resource provider (a first-party Microsoft service) needs to read the certificate
secret directly from Key Vault when importing the certificate.
[`Deployment/Deploy.ps1`](../../../Deploy.ps1) does this automatically on every deployment that
has `appServiceSites` configured. It checks first, so it never conflicts with a grant made by hand.

It grants the bot's own vault, plus any `managedKeyVaults` vault listed in a site's `keyVaults`:

```json
"appServiceSites": [
  { "resourceGroup": "rg-sites", "name": "my-app", "keyVaults": ["kv-web"] }
]
```

One Microsoft service principal imports certificates for **every** App Service site in the tenant,
so it gets the union of all sites' `keyVaults`. Application Gateway, API Management and other
target types still can't read those vaults. See
[Target → Key Vault Access](../key-vault-access.md). The equivalent manual command:

```powershell
# Microsoft Azure App Service resource provider's fixed, tenant-stable service principal ID
$appServiceRpObjectId = az ad sp show --id abfa0a7c-a6b6-4736-8310-5855508787cd --query id -o tsv

az role assignment create `
  --assignee-object-id $appServiceRpObjectId `
  --assignee-principal-type ServicePrincipal `
  --role "Key Vault Secrets User" `
  --scope <bot-keyvault-resource-id>
```

This grant is easy to miss when auditing because it's **not** the bot's own identity — it won't
show up filtering by the bot's principal ID. Verify it exists by filtering by role name instead:

```powershell
az role assignment list `
  --scope <keyvault-resource-id> `
  --query "[?roleDefinitionName=='Key Vault Secrets User']"
```

You should see an entry with `principalDisplayName` showing "Microsoft Azure App Service" or
similar.

## Verify Your Setup

```powershell
$botPrincipalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

az role assignment list `
  --scope /subscriptions/<sub>/resourceGroups/rg-sites `
  --query "[?principalId=='$botPrincipalId']"
```

You should see both **Website Contributor** and **Web Plan Contributor**.

## Next Step

Continue to [`configuration.md`](configuration.md) to register the target in the web UI.
