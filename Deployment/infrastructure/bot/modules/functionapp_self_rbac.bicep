targetScope = 'resourceGroup'

@description('Name of the Function App that needs rights to manage its own configuration.')
param functionAppName string

@description('Object ID of the managed identity assigned to the Function App.')
param principalId string

// Website Contributor, scoped to this Function App only: lets the app read/write
// its own application settings and restart itself, so the in-app settings page
// (DNS provider + ACME configuration) can apply changes without a redeploy.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles#website-contributor
var websiteContributorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'de139f84-1756-47ae-9be6-808fbbe84772')

resource functionApp 'Microsoft.Web/sites@2025-03-01' existing = {
  name: functionAppName
}

resource selfManagementRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: functionApp
  name: guid(functionApp.id, principalId, websiteContributorRoleDefinitionId)
  properties: {
    roleDefinitionId: websiteContributorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
