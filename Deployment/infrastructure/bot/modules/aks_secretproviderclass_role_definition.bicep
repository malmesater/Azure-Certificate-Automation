targetScope = 'subscription'

// Custom Azure role, created ONCE per subscription (not once per registered cluster) and reused
// by every aks_secretproviderclass_rbac.bicep role ASSIGNMENT — a role definition is scoped by
// its own assignableScopes, not by where a single assignment against it happens to live.
//
// WHY A CUSTOM ROLE AT ALL: verified against Microsoft's own current documentation while building
// AzureKubernetesDistributor — none of Azure's built-in AKS roles (Reader/Writer/Admin) grant
// access to a custom resource definition (CRD) like SecretProviderClass
// (secrets-store.csi.x-k8s.io/v1); they only cover a curated allowlist of BUILT-IN Kubernetes
// resource types. The generic data action for ANY CRD is
// Microsoft.ContainerService/managedClusters/customresources/{read,write} — narrowing that down
// to just this one CRD's group/kind requires an Azure ABAC condition on the role ASSIGNMENT (see
// aks_secretproviderclass_rbac.bicep), which Microsoft currently documents as a PREVIEW feature.
// Re-verify this whole file against a real cluster before relying on it in production — a preview
// feature can still change before GA. https://learn.microsoft.com/azure/aks/entra-id-authorization
var roleName = 'AutoCert AKS SecretProviderClass Writer'

resource secretProviderClassWriterRole 'Microsoft.Authorization/roleDefinitions@2022-04-01' = {
  name: guid(subscription().id, roleName)
  properties: {
    roleName: roleName
    description: 'Read/write access to SecretProviderClass custom resources on AKS clusters via Azure RBAC for Kubernetes Authorization, restricted to the secrets-store.csi.x-k8s.io/secretproviderclasses group/kind by an ABAC condition on the role assignment — created for AutoCert\'s AzureKubernetesDistributor. Grants nothing on any other custom resource or built-in Kubernetes resource type.'
    type: 'CustomRole'
    permissions: [
      {
        actions: []
        notActions: []
        dataActions: [
          'Microsoft.ContainerService/managedClusters/customresources/read'
          'Microsoft.ContainerService/managedClusters/customresources/write'
        ]
        notDataActions: []
      }
    ]
    assignableScopes: [
      subscription().id
    ]
  }
}

output roleDefinitionId string = secretProviderClassWriterRole.id
