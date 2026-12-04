targetScope = 'resourceGroup'

@description('Full ARM resource ID of the Azure API Management service to grant certificate-push access to.')
param apiManagementServiceResourceId string

@description('Object ID of the managed identity that needs to push certificates to this service.')
param principalId string

// API Management Service Contributor: the narrowest built-in role that covers a full GET + PATCH
// of a Microsoft.ApiManagement/service resource's hostnameConfigurations (AzureApiManagementDistributor
// fetches the whole service, mutates that array in place, then submits an
// ApiManagementServicePatch containing the full array back — see AzureApiManagementDistributor.cs).
// Unlike frontdoor_rbac.bicep's CDN Profile Contributor grant (scoped to a Microsoft.Cdn/profiles
// resource whose custom domains/secrets are separate CHILD resources), API Management's hostname
// configurations are an inline property of the service resource itself, so this can still be
// scoped to the service ITSELF rather than its whole resource group.
// Role GUID recalled from documentation, not verified against a live subscription (this
// deployment never runs `az` against the user's tenant) — confirm with
// `az role definition list --name "API Management Service Contributor"` before the first deploy.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles#api-management-service-contributor
var apiManagementServiceContributorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '312a565d-c81f-4fd8-895a-4e21e48d571c')

// API version matches the "current-ga" track Azure.ResourceManager.ApiManagement 1.3.1 (referenced
// by AzureApiManagementDistributor) targets — not verified against the DLL's own embedded
// constants, so re-check if this package is ever bumped and RBAC grants start failing unexpectedly.
resource apiManagementService 'Microsoft.ApiManagement/service@2024-05-01' existing = {
  name: last(split(apiManagementServiceResourceId, '/'))
}

resource apiManagementServiceRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: apiManagementService
  name: guid(apiManagementService.id, principalId, apiManagementServiceContributorRoleDefinitionId)
  properties: {
    roleDefinitionId: apiManagementServiceContributorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
