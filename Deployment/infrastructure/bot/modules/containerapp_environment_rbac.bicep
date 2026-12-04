targetScope = 'resourceGroup'

@description('Full ARM resource ID of the Azure Container Apps Managed Environment to grant certificate-push access to. Can be a different resource group/subscription than the Container App itself — see settings/resources/containerapps.settings.json.')
param managedEnvironmentResourceId string

@description('Object ID of the managed identity that needs to push certificates to this environment.')
param principalId string

// Container Apps ManagedEnvironments Contributor: covers Microsoft.App/managedEnvironments/*/write,
// which includes creating/updating the environment's Microsoft.App/managedEnvironments/certificates
// child resource — exactly what AzureContainerAppsDistributor's environment-certificate step needs
// (see containerapp_rbac.bicep's note for why the separate, app-scoped grant needed for the app's
// own ingress/customDomains PATCH can't reuse this role, and vice-versa: this role's actions are
// entirely under managedEnvironments/*, none under containerApps/*). Verified 2026-09 against a
// live subscription (`az role definition list --name "Container Apps ManagedEnvironments
// Contributor"`) rather than recalled from documentation. Scoped to just this ONE environment, not
// its resource group — certificates are the only child resource type this distributor creates, and
// this role does not grant anything outside Microsoft.App/managedEnvironments/* regardless of scope.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles/containers#container-apps-managedenvironments-contributor
var containerAppsManagedEnvironmentsContributorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '57cc5028-e6a7-4284-868d-0611c5923f8d')

// API version matches what Azure.ResourceManager.AppContainers (referenced by
// AzureContainerAppsDistributor) actually calls.
resource managedEnvironment 'Microsoft.App/managedEnvironments@2025-07-01' existing = {
  name: last(split(managedEnvironmentResourceId, '/'))
}

resource managedEnvironmentRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: managedEnvironment
  name: guid(managedEnvironment.id, principalId, containerAppsManagedEnvironmentsContributorRoleDefinitionId)
  properties: {
    roleDefinitionId: containerAppsManagedEnvironmentsContributorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
