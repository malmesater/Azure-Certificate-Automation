targetScope = 'resourceGroup'

@description('Name of the Storage account backing the Functions host (AzureWebJobsStorage), the Flex Consumption deployment container, the ACME state container, and the distribution/Entra registry tables.')
param storageAccountName string

@description('Object ID of the USER-assigned managed identity the Function App runs as. Deliberately never the app\'s own system-assigned principal: this module has to be deployable BEFORE the Function App exists (see the dependsOn in azuredeploy.bicep), which a system-assigned principal makes impossible because its object ID only comes into being when the app is created.')
param principalId string

// Everything the Functions host needs on the bot's own storage account once
// AzureWebJobsStorage authenticates with a managed identity instead of a connection string
// (Enterprise mode, where the storage account has allowSharedKeyAccess: false).
//
// The standard deployment grants only the table role, via modules/storage_table_rbac.bicep — it
// reaches blobs and queues through the shared key in its connection string, so it never needs
// the other two. That module and this one are mutually exclusive in azuredeploy.bicep: both
// assign the table role with the same deterministic name, guid(scope, principalId, roleId), so
// deploying both at once would be a duplicate resource.

// Storage Blob Data Owner rather than Contributor: the Durable Task storage provider takes and
// breaks blob leases for partition ownership, which needs the container-level management rights
// Contributor does not carry. This is also the role Microsoft documents for identity-based
// AzureWebJobsStorage connections.
// https://learn.microsoft.com/azure/azure-functions/functions-reference#connecting-to-host-storage-with-an-identity
var storageBlobDataOwnerRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'b7e6dc6d-f1e8-4753-8033-0f276bb0955b')

// Storage Queue Data Contributor: the Durable Task control and work-item queues.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles#storage-queue-data-contributor
var storageQueueDataContributorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '974c5e8b-45b9-4653-ba55-5f855dd0fb88')

// Storage Table Data Contributor: Durable Task's instance/history tables, plus the bot's own
// distribution target and Entra credential registries. Same role the standard deployment grants
// through modules/storage_table_rbac.bicep.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles#storage-table-data-contributor
var storageTableDataContributorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '0a9a7e1f-b9d0-4cc4-a60d-0319b160aaa3')

resource storageAccount 'Microsoft.Storage/storageAccounts@2025-06-01' existing = {
  name: storageAccountName
}

resource blobRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: storageAccount
  name: guid(storageAccount.id, principalId, storageBlobDataOwnerRoleDefinitionId)
  properties: {
    roleDefinitionId: storageBlobDataOwnerRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}

resource queueRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: storageAccount
  name: guid(storageAccount.id, principalId, storageQueueDataContributorRoleDefinitionId)
  properties: {
    roleDefinitionId: storageQueueDataContributorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}

resource tableRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: storageAccount
  name: guid(storageAccount.id, principalId, storageTableDataContributorRoleDefinitionId)
  properties: {
    roleDefinitionId: storageTableDataContributorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}

output blobRoleAssignmentId string = blobRoleAssignment.id
output queueRoleAssignmentId string = queueRoleAssignment.id
output tableRoleAssignmentId string = tableRoleAssignment.id
