# Arc-Enabled Machines — Access & Permissions

**Distribution targets:** `arc.linux.nginx`, `arc.linux.apache2`, `arc.windows.iis`

Unlike most other targets, the certificate itself is never touched by the bot's identity — the
Azure Key Vault VM extension (Linux and Windows both) reads it directly from Key Vault under the
**machine's own** identity. That means access here runs in **two directions**.

| Direction | Role | Scope | Why |
| --- | --- | --- | --- |
| **Bot → Machine** | Azure Connected Machine Resource Administrator | Machine itself | Lets the bot invoke `runCommands/write` (both OSes, to reload the web server or rebind IIS) and `extensions/write` (both OSes, to install/update the Key Vault VM extension) |
| **Machine → Key Vault** | Key Vault Secrets User | Bot's Key Vault, plus the vaults in the machine's own `keyVaults` | Lets the Key Vault VM extension itself read the certificate secret. |

Linux and Windows machines use the **same** roles and are registered in the **same** array — the
web server type (Nginx or Apache2) or IIS site name (Windows) is chosen when registering the
automation, not here. No new RBAC grant was needed for either OS's extension —
`Azure Connected Machine Resource Administrator` already covers `extensions/*`.

## Auto-Configure: Add to Deployment

Add your Arc machines to
[`Deployment/settings/resources/arc.settings.json`](../../../settings/templates/resources/arc.settings.example.json):

```json
"arcMachines": [
  { "resourceGroup": "rg-servers", "name": "web01", "principalId": "<web01's managed identity object id>" },
  { "resourceGroup": "rg-servers", "name": "web02", "principalId": "<web02's managed identity object id>" }
]
```

**Important:** the `principalId` field is required here (unlike most other arrays in this repo)
because Bicep can't derive a machine's own managed-identity object id from just its name.
Discover it once per machine:

```powershell
az connectedmachine show --resource-group rg-servers --name web01 --query identity.principalId -o tsv
```

Then redeploy. The Bicep deployment automatically grants both roles.

The machine's identity gets **Key Vault Secrets User** on the bot's own vault. To let it also read a
`managedKeyVaults` vault, for example one dedicated to this machine, list it in that machine's own
`keyVaults`: `{ ..., "principalId": "...", "keyVaults": ["kv-servers"] }`. Other machines and
target types never get it. See [Target → Key Vault Access](../key-vault-access.md).

> ⚠️ **Choose one path per resource: Auto-Configure or the manual grant below, not both.** A role
> granted here by hand makes a later deployment fail with `RoleAssignmentExists` once the same
> resource is added to the settings file. To switch to Auto-Configure, delete the manual
> assignment and then redeploy. See
> [Deploy fails with "RoleAssignmentExists"](../../troubleshooting/README.md#deploy-fails-with-roleassignmentexists).

## Manual Grants (CLI)

### Bot → Machine

```powershell
$botPrincipalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

az role assignment create `
  --assignee-object-id $botPrincipalId `
  --assignee-principal-type ServicePrincipal `
  --role "Azure Connected Machine Resource Administrator" `
  --scope /subscriptions/<sub>/resourceGroups/rg-servers/providers/Microsoft.HybridCompute/machines/web01
```

### Machine → Key Vault

```powershell
$machinePrincipalId = "<web01's managed identity object id>"

az role assignment create `
  --assignee-object-id $machinePrincipalId `
  --assignee-principal-type ServicePrincipal `
  --role "Key Vault Secrets User" `
  --scope <bot-keyvault-resource-id>
```

Note the two commands grant two **different** principals — don't mix up which `<...-principal-id>`
goes with which command.

## Verify Your Setup

```powershell
$botPrincipalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

az role assignment list `
  --scope /subscriptions/<sub>/resourceGroups/rg-servers/providers/Microsoft.HybridCompute/machines/web01 `
  --query "[?principalId=='$botPrincipalId']"
```

You should see an `Azure Connected Machine Resource Administrator` assignment. Check the machine's
own Key Vault grant the same way, scoped to the Key Vault and filtered by the machine's
`principalId`.

## Note on Role GUID

The "Azure Connected Machine Resource Administrator" role GUID baked into
[`Deployment/infrastructure/bot/modules/arcmachine_rbac.bicep`](../../../infrastructure/bot/modules/arcmachine_rbac.bicep)
was recalled from documentation, not verified against a live subscription. Confirm with
`az role definition list --name "Azure Connected Machine Resource Administrator"` before assuming
the manual command above is wrong, and check whether Azure has since added a narrower built-in
role covering only run-command write (none did as of writing).

## Next Step

Continue to [`configuration.md`](configuration.md) to register the target in the web UI.
