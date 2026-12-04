# Application Gateways — Access & Permissions

**Distribution target:** `azure.application-gateway`

The role grants run in **different directions**:

| Direction | Role | Scope | Why |
| --- | --- | --- | --- |
| **Bot → Gateway** | Network Contributor | Gateway itself | Update the gateway's SSL certificates |
| **Bot → Gateway's subnet** | Network Contributor | The subnet used by the gateway's IP configuration | Azure separately requires "join" permission on this subnet for every PUT of the gateway resource, regardless of certificate source (see [aka.ms/agsubnetjoin](https://aka.ms/agsubnetjoin)) |
| **Bot → Gateway's user-assigned identity** (`keyVaultReference` source only, **once an identity is attached**) | Managed Identity Operator | The gateway's user-assigned identity resource (`Microsoft.ManagedIdentity/userAssignedIdentities/...`), **not** the gateway itself | Every distribution PUT re-affirms the gateway's linked identity, even when the PUT payload never touches the `identity` block — **automatable**: set `identityName` in `appgw.settings.json` (see below); otherwise manual, one-time |
| **Gateway's user-assigned identity → Key Vault** (`keyVaultReference` source only) | Key Vault Secrets User | Bot's Key Vault, plus any `managedKeyVaults` vault listed in the gateway's own `keyVaults` (e.g. a vault dedicated to that gateway). Never other targets' vaults | Lets the gateway read the certificate secret with its own identity — **automatable**: the same `identityName` in `appgw.settings.json` (see below); otherwise manual, one-time |

Without the subnet grant, every distribution attempt fails with a 409
`ApplicationGatewayInsufficientPermissionOnSubnet` error — even for a PUT that only changes SSL
certificates and doesn't touch the IP configuration at all.

⚠️ **Easy to miss:** the "Bot → Gateway's user-assigned identity" grant above is a **separate**
requirement from "Bot → Gateway" `Network Contributor`, and only becomes necessary the moment you
attach a user-assigned identity to the gateway (see
[Requirements](requirements.md)).
Before that, the bot's `Network Contributor` on the gateway is all it needs, because the distributor
does a full GET+PUT of the gateway resource on every distribution
(see `Deployment/settings/resources/appgw.settings.json`'s `_applicationGateways_comment`). Once the
gateway carries a linked identity, Azure ARM requires the PUT's caller to also hold
`Microsoft.ManagedIdentity/userAssignedIdentities/*/assign/action` on that identity resource —
**regardless of whether the identity block actually changes in the PUT**. Skipping this grant fails
distribution with `LinkedAuthorizationFailed`, even though `Network Contributor` on the gateway is
already correctly in place. See [`troubleshooting.md`](troubleshooting.md) for the exact error text.

⚠️ **Also easy to miss:** a missing "Gateway → Key Vault" grant doesn't only break the new
certificate. The gateway validates **every** Key Vault-linked SSL certificate on every PUT, so a
single unreadable secret fails the whole distribution with `ApplicationGatewayKeyVaultSecretException`
and flips **all** of the gateway's SSL certificates to `Failed`, including ones linked to other,
perfectly readable vaults. This typically shows up when a gateway already uses certificates from
its own Key Vault and the bot then links its first one from the bot's vault.

Both identity-related grants can be automated. Each one's scope is a resource the deployment
already manages roles on (the gateway's identity, or the bot's own vaults). The gateway's identity
must already exist and be attached; the deployment only resolves it by name. See "Auto-Configure"
below.

## Auto-Configure: Add to Deployment

Add your Application Gateways to
[`Deployment/settings/resources/appgw.settings.json`](../../../settings/templates/resources/appgw.settings.example.json):

```json
"applicationGateways": [
  { "resourceGroup": "rg-network", "name": "my-gateway", "vnetName": "vnet-network", "subnetName": "appgw-subnet", "identityName": "id-appgw-my-gateway" },
  { "resourceGroup": "rg-network", "name": "my-other-gateway", "vnetName": "vnet-network", "subnetName": "appgw-subnet" }
]
```

Then redeploy. This grants the bot's identity **Network Contributor** on each gateway, **and** a
second **Network Contributor** grant scoped to the `vnetName`/`subnetName` you specify.
`vnetName`/`subnetName` are required for the subnet grant to happen automatically — omitting them
skips it, and you'd need to grant that subnet permission manually (below) or every distribution
attempt will fail. If the VNet lives in a different resource group or subscription than the
gateway, also set `vnetResourceGroup`/`vnetSubscriptionId`.

**`identityName`** (as set on `my-gateway` above) additionally grants the bot's identity
**Managed Identity Operator** scoped to that already-attached user-assigned identity — this is the
"Bot → Gateway's user-assigned identity" grant from the table above, made automatic. It only
applies once you've completed the manual identity-attachment step in
[Requirements](requirements.md)
— `identityName` just tells this deployment which already-attached identity to grant against,
it does not attach one itself. Set `identityResourceGroup`/`identitySubscriptionId` only if that
identity lives somewhere other than the gateway's own resource group/subscription.

The same `identityName` also grants **that identity** (the gateway's, not the bot's)
**Key Vault Secrets User** on the bot's own Key Vault. This is the "Gateway's user-assigned identity
→ Key Vault" grant from the table above, made automatic.

**`keyVaults`** (optional) lists `managedKeyVaults` vaults this gateway may also read, typically a
vault dedicated to it: `"keyVaults": ["kv-appgw-my-gateway"]`. It is granted on those vaults only,
so a vault dedicated to one gateway is never readable by another gateway or another target type.
List every vault the gateway has certificates linked from, or distribution fails with
`ApplicationGatewayKeyVaultSecretException`. `Deploy.ps1` stops before deploying if a name isn't in
`managedKeyVaults`. Every other target type follows the same rule; see
[Target → Key Vault Access](../key-vault-access.md).

Omitting `identityName` (as on `my-other-gateway` above) skips both identity grants. That's fine for
the `pfx` certificate source, or if you'd rather grant them manually (below).

> **Upgrading from 1.0.x with `Key Vault Secrets User` already granted by hand?** Delete those
> manual assignments (on each vault) before redeploying, or the deployment fails with
> `RoleAssignmentExists`. See the warning under "Manual Grants" below.

> ⚠️ **Choose one path per resource: Auto-Configure or the manual grant below, not both.** A role
> granted here by hand makes a later deployment fail with `RoleAssignmentExists` once the same
> resource is added to the settings file. To switch to Auto-Configure, delete the manual
> assignment and then redeploy. See
> [Deploy fails with "RoleAssignmentExists"](../../troubleshooting/README.md#deploy-fails-with-roleassignmentexists).

## Manual Grants (CLI)

### Bot → Gateway and Subnet

```powershell
$botPrincipalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

# Gateway itself
az role assignment create `
  --assignee-object-id $botPrincipalId `
  --assignee-principal-type ServicePrincipal `
  --role "Network Contributor" `
  --scope /subscriptions/<sub>/resourceGroups/rg-network/providers/Microsoft.Network/applicationGateways/my-gateway

# Subnet used by the gateway's IP configuration
az role assignment create `
  --assignee-object-id $botPrincipalId `
  --assignee-principal-type ServicePrincipal `
  --role "Network Contributor" `
  --scope /subscriptions/<sub>/resourceGroups/rg-network/providers/Microsoft.Network/virtualNetworks/vnet-network/subnets/appgw-subnet
```

Find the subnet resource ID with:

```powershell
az network application-gateway show --resource-group <rg> --name <gateway-name> --query "gatewayIPConfigurations[0].subnet.id" -o tsv
```

### Bot → Gateway's user-assigned identity (manual fallback — prefer `identityName` in Auto-Configure above)

Required as soon as the gateway has a user-assigned managed identity attached (`keyVaultReference`
source) — see the warning above. Grant it **before** registering/redistributing to this target, or
every distribution attempt fails with `LinkedAuthorizationFailed`. Only use this manual path if you
can't set `identityName` in `appgw.settings.json` and redeploy instead.

```powershell
$botPrincipalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv
$gatewayIdentityId = az network application-gateway show --resource-group rg-network --name my-gateway --query "identity.userAssignedIdentities | keys(@)[0]" -o tsv

az role assignment create `
  --assignee-object-id $botPrincipalId `
  --assignee-principal-type ServicePrincipal `
  --role "Managed Identity Operator" `
  --scope $gatewayIdentityId
```

Note the scope is the **identity resource itself**
(`.../Microsoft.ManagedIdentity/userAssignedIdentities/<name>`), not the gateway — this is a
different resource than the "Bot → Gateway" grant above, easy to confuse since both involve the
same gateway.

Equivalently, in Azure Portal: the gateway's user-assigned identity resource (**not** the gateway)
→ **Access Control (IAM)** → **Add role assignment** → select **Managed Identity Operator** → add
the bot's identity (function app name) as the member.

### Gateway → Key Vault (manual fallback — prefer `identityName` in Auto-Configure above)

Only needed for gateways whose entry omits `identityName`: grant the Application Gateway's
user-assigned managed identity `Key Vault Secrets User` on the bot's Key Vault, and on every
`managedKeyVaults` vault it may get certificates from. This step is skipped entirely for the `pfx`
certificate source.

```powershell
# Discover the gateway's user-assigned identity object ID
$gatewayId = az network application-gateway show --resource-group rg-network --name my-gateway --query "identity.userAssignedIdentities | keys(@)[0]" -o tsv
$identityObjectId = az identity show --ids $gatewayId --query principalId -o tsv

az role assignment create `
  --assignee-object-id $identityObjectId `
  --assignee-principal-type ServicePrincipal `
  --role "Key Vault Secrets User" `
  --scope <bot-keyvault-resource-id>
```

Equivalently, in Azure Portal: bot's Key Vault → **Access Control (IAM)** → **Add role
assignment** → select **Key Vault Secrets User** → add the gateway's user-assigned managed
identity as the member.

## Verify Your Setup

```powershell
$botPrincipalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

az role assignment list `
  --scope /subscriptions/<sub>/resourceGroups/rg-network/providers/Microsoft.Network/applicationGateways/my-gateway `
  --query "[?principalId=='$botPrincipalId']"
```

You should see a `Network Contributor` assignment. Repeat against the subnet's resource ID for the
subnet grant, and against the Key Vault's resource ID (filtering by
`identityObjectId`/`roleDefinitionName=='Key Vault Secrets User'`) for the gateway → Key Vault
grant.

For the gateway's user-assigned identity grant (only relevant once an identity is attached), check
against the identity resource's own ID instead of the gateway's:

```powershell
az role assignment list `
  --scope $gatewayIdentityId `
  --query "[?principalId=='$botPrincipalId']"
```

You should see a `Managed Identity Operator` assignment here.

## Note on Role GUID

The "CDN Profile Contributor" role used elsewhere in this repo was recalled from documentation,
not verified against a live subscription — this doesn't apply to Application Gateway's
"Network Contributor", which is a well-known built-in role, but if an automatic grant here ever
fails to resolve, confirm the exact role name/GUID with `az role definition list --name "Network
Contributor"` before assuming the command above is wrong. "Managed Identity Operator"'s GUID
(`f1a07417-d97a-45cb-824c-7a7467783830`, used by `identityName`'s automatic grant and the manual
command above) **was** verified against a live subscription, as was "Key Vault Secrets User"'s
(`4633458b-17de-408a-b874-0445c86b69e6`, used by the gateway → Key Vault grant).

## Next Step

Continue to [`configuration.md`](configuration.md) to register the target in the web UI.
