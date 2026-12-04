targetScope = 'resourceGroup'

@description('Full ARM resource ID of the Azure Front Door / CDN profile to grant certificate-push access to.')
param frontDoorProfileResourceId string

@description('Object ID of the managed identity that needs to push certificates to this profile.')
param principalId string

// CDN Profile Contributor: manage a Microsoft.Cdn/profiles resource and everything nested under
// it (custom domains, secrets, routes, endpoints). Unlike appservice_rbac.bicep's grant, this can
// be scoped to the profile ITSELF rather than its whole resource group: AzureFrontDoorDistributor
// creates Microsoft.Cdn/profiles/secrets and Microsoft.Cdn/profiles/customDomains resources, both
// CHILDREN of the profile (not siblings the way Microsoft.Web/certificates is a sibling of the
// site) — Azure RBAC grants rights to create a child resource at the parent's scope, so there's
// no need to go wider.
// Role GUID recalled from documentation, not verified against a live subscription (this
// deployment never runs `az` against the user's tenant) — confirm with
// `az role definition list --name "CDN Profile Contributor"` before the first deploy.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles#cdn-profile-contributor
var cdnProfileContributorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'ec156ff8-a8d1-4d15-830c-5b80698ca432')

// API version matches what Azure.ResourceManager.Cdn 1.5.1 (referenced by AzureFrontDoorDistributor) actually calls.
resource profile 'Microsoft.Cdn/profiles@2025-06-01' existing = {
  name: last(split(frontDoorProfileResourceId, '/'))
}

resource profileRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: profile
  name: guid(profile.id, principalId, cdnProfileContributorRoleDefinitionId)
  properties: {
    roleDefinitionId: cdnProfileContributorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
