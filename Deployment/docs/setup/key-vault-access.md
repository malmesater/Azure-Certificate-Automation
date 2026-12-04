# Target → Key Vault Access

Most distribution targets read the certificate **from Key Vault themselves**: the bot only tells
them which secret to use. The target therefore needs **Key Vault Secrets User** on the vault the
certificate lives in. This page covers how the deployment grants that for every target type, and
how to keep a vault dedicated to one target out of reach of the others.

This is separate from the bot's own access to your vaults. The bot always gets full access to its
own vault and to every vault in `managedKeyVaults`, because it issues, renews and distributes from
them.

## The Rule

> A target always gets read access to **the bot's own (central) vault**, plus **only** the
> `managedKeyVaults` vaults listed in that target's own `keyVaults`.

So if `kv-appgw` is dedicated to an Application Gateway and `kv-apim` to an API Management service,
the gateway can read the central vault and `kv-appgw`, and the API Management service can read the
central vault and `kv-apim`. Neither can read the other's vault.

```jsonc
// Deployment/settings/default.settings.json — the bot manages both dedicated vaults
"managedKeyVaults": [
  { "resourceGroup": "rg-network", "name": "kv-appgw" },
  { "resourceGroup": "rg-apis", "name": "kv-apim" }
]

// Deployment/settings/resources/appgw.settings.json
"applicationGateways": [
  { "resourceGroup": "rg-network", "name": "my-gateway", "vnetName": "vnet-network", "subnetName": "appgw-subnet",
    "identityName": "id-appgw-my-gateway", "keyVaults": ["kv-appgw"] }
]

// Deployment/settings/resources/apim.settings.json
"apiManagementServices": [
  { "resourceGroup": "rg-apis", "name": "my-apim", "keyVaultIdentity": "system", "keyVaults": ["kv-apim"] }
]
```

A vault listed in `keyVaults` must also be in `managedKeyVaults`, otherwise the bot can't put
certificates there in the first place. `Deploy.ps1` stops before deploying if a name doesn't match,
so a typo can't silently leave a target without access.

## Per Target Type

| Target type | Settings file | Whose identity reads Key Vault | How to point the deployment at it |
| --- | --- | --- | --- |
| Application Gateway | `appgw.settings.json` | The gateway's user-assigned identity | `identityName` |
| API Management | `apim.settings.json` | The service's identity | `"keyVaultIdentity": "system"`, or `identityName` for a user-assigned one |
| Container Apps | `containerapps.settings.json` | The **Managed Environment's** identity | `"keyVaultIdentity": "system"`, or `identityName` for a user-assigned one |
| AKS | `aks.settings.json` | The workload identity used by the Secrets Store CSI driver | `identityName` |
| Virtual Machines | `vm.settings.json` | The VM's managed identity | `principalId` (already required) |
| Azure Arc machines | `arc.settings.json` | The machine's managed identity | `principalId` (already required) |
| App Service | `appservice.settings.json` | "Microsoft Azure App Service", a tenant-wide Microsoft service | Nothing, handled by `Deploy.ps1` |
| Front Door | `frontdoor.settings.json` | "Microsoft.AzureFrontDoor-Cdn", a tenant-wide Microsoft service | Nothing, handled by `Deploy.ps1` |

Every target type accepts `keyVaults`. Notes per type:

- **`identityName`** names an existing user-assigned identity. `identityResourceGroup` and
  `identitySubscriptionId` are only needed when it lives somewhere other than the target's own
  resource group and subscription (for Container Apps: the environment's).
- **`keyVaultIdentity: "system"`** uses the resource's system-assigned identity. It must already be
  enabled on the resource, or the deployment fails on a missing `principalId`.
- **Without an identity field** (`identityName` or `keyVaultIdentity`), nothing is granted for that
  target and the manual grant in its `access.md` applies. `keyVaults` without an identity is
  rejected by `Deploy.ps1`.
- **App Service and Front Door** don't use an identity of their own. Every site or profile in the
  tenant reads Key Vault through the same Microsoft service principal. `Deploy.ps1` grants that
  principal the central vault plus the **union** of all sites' (or profiles') `keyVaults`. A vault
  listed for one App Service site is therefore readable by the App Service platform for all sites,
  but still not by Application Gateway, API Management or any other target type.
- **Front Door's** service principal isn't present in a tenant until it has been registered once.
  `Deploy.ps1` registers it when needed. If your account isn't allowed to, it prints the exact
  manual commands as a warning and continues with the deployment.

## Things to Know

- **Granting is additive.** Removing a vault from `keyVaults`, or a target from its settings file,
  does not remove the role assignment. Delete it yourself:
  `az role assignment delete --assignee <principal-id> --scope <vault-resource-id> --role "Key Vault Secrets User"`.
- **Already granted by hand?** For the identity-based targets (Application Gateway, API
  Management, Container Apps, AKS, VMs and Arc), delete the manual assignment before the first
  deployment that grants it, or the deployment fails with `RoleAssignmentExists`. See
  [Deploy fails with "RoleAssignmentExists"](../troubleshooting/README.md#deploy-fails-with-roleassignmentexists).
  App Service and Front Door are checked first and never conflict.
- **Vaults the bot doesn't manage** (not in `managedKeyVaults`) are never granted automatically.
  Make those grants manually, as described in each target's `access.md`.
- **Access-policy vaults:** these grants are Azure RBAC role assignments. A vault still on the
  legacy access-policy permission model ignores them. Grant **Get** and **List** secret permissions
  under **Access policies** instead.

## See Also

- [Setup Guides](README.md) — how the bot's own permissions work
- Each target's `access.md` — the bot's own roles on that target, and manual grants
