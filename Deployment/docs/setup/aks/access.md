# AKS — Access & Permissions

**Distribution target:** `azure.aks`

Three separate grants, spanning both ARM and the Kubernetes API itself:

| Direction | Role | Scope | Why |
| --- | --- | --- | --- |
| **Bot → ARM (cluster)** | Azure Kubernetes Service Cluster User Role | The cluster itself | Read the cluster's own API server FQDN + CA certificate (`ManagedClusters_ListClusterUserCredentials`) — the returned kubeconfig's `exec`/`kubelogin` section is discarded; this bot authenticates with its own Microsoft Entra token instead |
| **Bot → Kubernetes API** | Custom role + Azure ABAC condition (⚠️ preview) | The cluster itself | Read/write the `SecretProviderClass` custom resource only — nothing else on the cluster |
| **CSI driver → Key Vault** | Key Vault Secrets User | Bot's Key Vault, plus the vaults in the cluster's own `keyVaults` | The Azure Workload Identity federated in [Requirements](requirements.md) reads the certificate directly — not this bot's identity. **Automatable** via `identityName` (see below); otherwise manual, one-time |

## Why a custom role at all

Verified against Microsoft's own current documentation while building this: none of Azure's
built-in AKS roles (Reader/Writer/Admin) grant access to a custom resource definition (CRD) like
`SecretProviderClass` — they only cover a curated allowlist of *built-in* Kubernetes resource
types. The generic data action for *any* CRD is
`Microsoft.ContainerService/managedClusters/customresources/{read,write}`; narrowing that down to
just this one CRD's group/kind (`secrets-store.csi.x-k8s.io`/`secretproviderclasses`) requires an
Azure **ABAC condition** on the role assignment — a feature Microsoft currently labels **preview**.
See `Deployment/infrastructure/bot/modules/aks_secretproviderclass_role_definition.bicep` and
`aks_secretproviderclass_rbac.bicep` for the full role definition and condition text.

## Auto-Configure: Add to Deployment

Add your clusters to
[`Deployment/settings/resources/aks.settings.json`](../../../settings/templates/resources/aks.settings.example.json):

```json
"aksClusters": [
  { "resourceGroup": "rg-aks", "name": "my-cluster", "identityName": "id-example-com-tls", "keyVaults": ["kv-aks"] }
]
```

Then redeploy. This grants the first two roles above automatically.

The third ("CSI driver → Key Vault") is granted when `identityName` names the user-assigned
identity you federated as the workload identity in [Requirements](requirements.md) (set
`identityResourceGroup`/`identitySubscriptionId` if it isn't in the cluster's resource group). It
gets **Key Vault Secrets User** on the bot's own vault, plus only the `managedKeyVaults` vaults in
`keyVaults`. See [Target → Key Vault Access](../key-vault-access.md) for the full rule. Leave
`identityName` out to grant it manually below.

> ⚠️ **Choose one path per resource: Auto-Configure or the manual grant below, not both.** A role
> granted here by hand makes a later deployment fail with `RoleAssignmentExists` once the same
> resource is added to the settings file. To switch to Auto-Configure, delete the manual
> assignment and then redeploy. See
> [Deploy fails with "RoleAssignmentExists"](../../troubleshooting/README.md#deploy-fails-with-roleassignmentexists).

## Manual Grants (CLI)

### Bot → ARM (cluster)

```powershell
$botPrincipalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv
$clusterId = az aks show --resource-group rg-aks --name my-cluster --query id -o tsv

az role assignment create --assignee-object-id $botPrincipalId --assignee-principal-type ServicePrincipal --role "Azure Kubernetes Service Cluster User Role" --scope $clusterId
```

### Bot → Kubernetes API (custom role + ABAC condition)

```powershell
# One-time per subscription: create the custom role (see the .bicep file for the exact JSON)
az role definition create --role-definition @aks-secretproviderclass-writer.json

az role assignment create `
  --role "AutoCert AKS SecretProviderClass Writer" `
  --assignee-object-id $botPrincipalId `
  --assignee-principal-type ServicePrincipal `
  --scope $clusterId `
  --condition "(  (!(ActionMatches{'Microsoft.ContainerService/managedClusters/customresources/read'} OR ActionMatches{'Microsoft.ContainerService/managedClusters/customresources/write'}))  OR  (@Request[Microsoft.ContainerService/managedClusters/customResources:group] StringEqualsIgnoreCase 'secrets-store.csi.x-k8s.io' AND @Request[Microsoft.ContainerService/managedClusters/customResources:kind] StringEqualsIgnoreCase 'secretproviderclasses'))" `
  --condition-version "2.0"
```

### CSI driver → Key Vault (manual fallback — prefer `identityName` above)

Only for clusters without `identityName` in `aks.settings.json`, or for vaults the bot doesn't
manage.

```powershell
# The workload identity from Requirements — its object (principal) ID, not its client ID
$principalId = az identity show --resource-group <rg> --name id-example-com-tls --query principalId -o tsv

az role assignment create --assignee-object-id $principalId --assignee-principal-type ServicePrincipal --role "Key Vault Secrets User" --scope <bot-keyvault-resource-id>
```

(This is the Azure Workload Identity from [Requirements](requirements.md), not the bot's own
identity.)

## Verify Your Setup

```powershell
az role assignment list --scope $clusterId --query "[?principalId=='$botPrincipalId']"
```

You should see both the Cluster User Role and the custom SecretProviderClass Writer role (with a
condition attached). New Azure RBAC for Kubernetes role assignments can take up to 5 minutes to
propagate.

## Next Step

Continue to [`configuration.md`](configuration.md) to register the target in the web UI.
