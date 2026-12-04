targetScope = 'resourceGroup'

@description('Full ARM resource ID of the Data Collection Rule created by modules/compliance_reporting.bicep (its dataCollectionRuleResourceId output). Split apart below to resolve the \'existing\' reference, since a cross-scoped module cannot take a resource symbol as a param.')
param dataCollectionRuleResourceId string

@description('Object ID of the managed identity that publishes compliance events (the Function App\'s own identity — system- or user-assigned, matching whichever this deployment uses elsewhere).')
param principalId string

resource dataCollectionRule 'Microsoft.Insights/dataCollectionRules@2023-03-11' existing = {
  name: last(split(dataCollectionRuleResourceId, '/'))
}

// Monitoring Metrics Publisher: the narrowest built-in role that can post data via a Data
// Collection Rule's ingestion endpoint. Scoped to exactly this DCR, not the workspace or any
// broader scope.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles#monitoring-metrics-publisher
var monitoringMetricsPublisherRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '3913510d-42f4-4e42-8a64-420c390055eb')

resource dcrRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: dataCollectionRule
  name: guid(dataCollectionRule.id, principalId, monitoringMetricsPublisherRoleDefinitionId)
  properties: {
    roleDefinitionId: monitoringMetricsPublisherRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
