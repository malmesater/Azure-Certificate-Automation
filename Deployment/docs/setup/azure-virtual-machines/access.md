# Native Azure Virtual Machines — Access & Permissions

**Distribution targets:** `azure.vm.linux.nginx`, `azure.vm.linux.apache2`, `azure.vm.windows.iis`

Like Arc machines, the certificate itself is never touched by the bot's identity — the Azure Key
Vault VM extension (Linux and Windows both) reads it directly from Key Vault under the **machine's
own** identity. Access here runs in **two directions**.

| Direction | Role | Scope | Why |
| --- | --- | --- | --- |
| **Bot → Machine** | Virtual Machine Contributor | Machine itself | Lets the bot invoke `runCommands/write` (both OSes, to reload the web server or rebind IIS) and `extensions/write` (both OSes, to install/update the Key Vault VM extension) |
| **Machine → Key Vault** | Key Vault Secrets User | Bot's Key Vault, plus the vaults in the machine's own `keyVaults` | Lets the Key Vault VM extension itself read the certificate secret. |

Linux and Windows machines use the **same** roles and are registered in the **same** array. No new
RBAC grant was needed for either OS's extension — `Virtual Machine Contributor` already covers
`extensions/*`.

**Note on role breadth:** `Virtual Machine Contributor` is broader than strictly necessary (full
VM management vs. just Run Command access). A custom role scoped to only
`Microsoft.Compute/virtualMachines/runCommands/*` is a possible future tightening — see the note in
[`Deployment/infrastructure/bot/modules/virtualmachine_rbac.bicep`](../../../infrastructure/bot/modules/virtualmachine_rbac.bicep).

## Auto-Configure: Add to Deployment

Add your Virtual Machines to
[`Deployment/settings/resources/vm.settings.json`](../../../settings/templates/resources/vm.settings.example.json):

```json
"virtualMachines": [
  { "resourceGroup": "rg-servers", "name": "vm-web01", "principalId": "<vm-web01's managed identity object id>" },
  { "resourceGroup": "rg-servers", "name": "vm-web02", "principalId": "<vm-web02's managed identity object id>" }
]
```

**Important:** the `principalId` field is required here because Bicep can't derive a machine's own
managed-identity object id from just its name. Discover it once per machine:

```powershell
az vm show --resource-group rg-servers --name vm-web01 --query identity.principalId -o tsv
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
  --role "Virtual Machine Contributor" `
  --scope /subscriptions/<sub>/resourceGroups/rg-servers/providers/Microsoft.Compute/virtualMachines/vm-web01
```

### Machine → Key Vault

```powershell
$machinePrincipalId = "<vm-web01's managed identity object id>"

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
  --scope /subscriptions/<sub>/resourceGroups/rg-servers/providers/Microsoft.Compute/virtualMachines/vm-web01 `
  --query "[?principalId=='$botPrincipalId']"
```

You should see a `Virtual Machine Contributor` assignment. Check the machine's own Key Vault grant
the same way, scoped to the Key Vault and filtered by the machine's `principalId`.

## Next Step

Continue to [`configuration.md`](configuration.md) to register the target in the web UI.
