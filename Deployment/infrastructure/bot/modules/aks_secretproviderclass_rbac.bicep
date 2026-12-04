targetScope = 'resourceGroup'

@description('Full ARM resource ID of the AKS cluster to grant SecretProviderClass write access on.')
param clusterResourceId string

@description('Resource ID of the aks_secretproviderclass_role_definition.bicep custom role (created once per subscription).')
param roleDefinitionId string

@description('Object ID of the managed identity that needs to write SecretProviderClass custom resources on this cluster.')
param principalId string

resource cluster 'Microsoft.ContainerService/managedClusters@2025-05-01' existing = {
  name: last(split(clusterResourceId, '/'))
}

// ABAC condition (PREVIEW at the time this was written — re-verify against a real cluster; see
// aks_secretproviderclass_role_definition.bicep) restricting the custom role's otherwise-blanket
// "any custom resource" dataActions down to exactly the Secrets Store CSI Driver's
// SecretProviderClass CRD. Generalizes Microsoft's own single-action ("...customresources/read"
// only) documented example to cover both the read and write actions this role grants — the
// negated OR lets every OTHER action (built-in resources, actions outside this role entirely)
// pass through unconditionally; only an actual customresources/read or /write is restricted by
// group+kind. NOTE this only restricts by CRD group/kind, not by Kubernetes namespace — the
// ABAC condition attributes AKS currently exposes for this preview feature don't include a
// namespace attribute, so this grant is effectively cluster-wide for the SecretProviderClass CRD
// specifically (still far narrower than any built-in role, which would also cover unrelated
// workload resources).
var secretProviderClassAbacCondition = '(  (!(ActionMatches{\'Microsoft.ContainerService/managedClusters/customresources/read\'} OR ActionMatches{\'Microsoft.ContainerService/managedClusters/customresources/write\'}))  OR  (@Request[Microsoft.ContainerService/managedClusters/customResources:group] StringEqualsIgnoreCase \'secrets-store.csi.x-k8s.io\' AND @Request[Microsoft.ContainerService/managedClusters/customResources:kind] StringEqualsIgnoreCase \'secretproviderclasses\'))'

resource secretProviderClassRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: cluster
  name: guid(cluster.id, principalId, roleDefinitionId, 'secretproviderclasses')
  properties: {
    roleDefinitionId: roleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
    condition: secretProviderClassAbacCondition
    conditionVersion: '2.0'
    description: 'Restricted (via ABAC condition) to secrets-store.csi.x-k8s.io/secretproviderclasses only — see aks_secretproviderclass_role_definition.bicep.'
  }
}
