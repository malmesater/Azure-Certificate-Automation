targetScope = 'resourceGroup'

@description('Name of the Storage account hosting the distribution target registry table.')
param storageAccountName string

@description('Object ID of the managed identity that needs read/write access to the registry table.')
param principalId string

// Storage Table Data Contributor: read/write access to Azure Table Storage.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles#storage-table-data-contributor
var storageTableDataContributorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '0a9a7e1f-b9d0-4cc4-a60d-0319b160aaa3')

resource storageAccount 'Microsoft.Storage/storageAccounts@2025-06-01' existing = {
  name: storageAccountName
}

resource registryStorageRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: storageAccount
  name: guid(storageAccount.id, principalId, storageTableDataContributorRoleDefinitionId)
  properties: {
    roleDefinitionId: storageTableDataContributorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
