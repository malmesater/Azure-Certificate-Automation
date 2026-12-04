targetScope = 'resourceGroup'

@description('Full ARM resource ID of the AKS cluster to grant credential-listing access to.')
param clusterResourceId string

@description('Object ID of the managed identity that needs to authenticate to this cluster\'s Kubernetes API.')
param principalId string

// Azure Kubernetes Service Cluster User Role: the built-in role covering exactly
// Microsoft.ContainerService/managedClusters/listClusterUserCredential/action (plus a plain
// resource read) — nothing more. AzureKubernetesDistributor calls this ARM operation purely to
// read the cluster's own API server FQDN and CA certificate out of the returned kubeconfig; it
// deliberately discards that kubeconfig's exec/auth-provider section (which would otherwise
// require the kubelogin binary) and authenticates with the bot's own Microsoft Entra token
// instead — see AzureKubernetesDistributor.cs's remarks. This role grants nothing on the
// Kubernetes API itself; see aks_secretproviderclass_rbac.bicep for that.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles/containers#azure-kubernetes-service-cluster-user-role
var aksClusterUserRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4abbcc35-e782-43d8-92c5-2d3f1bd2253f')

resource cluster 'Microsoft.ContainerService/managedClusters@2025-05-01' existing = {
  name: last(split(clusterResourceId, '/'))
}

resource clusterUserRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: cluster
  name: guid(cluster.id, principalId, aksClusterUserRoleDefinitionId)
  properties: {
    roleDefinitionId: aksClusterUserRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
