targetScope = 'resourceGroup'

@description('Full ARM resource ID of the release storage account to grant read access to.')
param releaseStorageAccountResourceId string

@description('Object ID of the managed identity that needs to read the release storage account.')
param principalId string

// Storage Blob Data Reader: read blob content/metadata within this storage account only. Lets the
// bot read the "version" metadata on the "latest" release blob (see Services/UpdateCheckService.cs)
// to detect when a newer release is available — nothing broader, no write access.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles#storage-blob-data-reader
var storageBlobDataReaderRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '2a2b9908-6ea1-4ae2-8e65-a410df84e7d1')

resource releaseStorageAccount 'Microsoft.Storage/storageAccounts@2025-06-01' existing = {
  name: last(split(releaseStorageAccountResourceId, '/'))
}

resource releaseStorageRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: releaseStorageAccount
  name: guid(releaseStorageAccount.id, principalId, storageBlobDataReaderRoleDefinitionId)
  properties: {
    roleDefinitionId: storageBlobDataReaderRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
