targetScope = 'resourceGroup'

@description('Name of the Storage account holding the Event Grid queue bridge\'s destination queue. Must live in this resource group.')
param storageAccountName string

@description('Principal ID of the Event Grid System Topic\'s system-assigned identity (modules/eventgrid_queue_bridge.bicep\'s systemTopicPrincipalId output).')
param principalId string

// Deliberately its own module rather than folded into eventgrid_queue_bridge.bicep or
// storage_identity_rbac.bicep: ARM requires a role assignment's scope to match its own template's
// deployment scope, eventgrid_queue_bridge.bicep is scoped to the Key Vault's resource group (which
// can differ from this one), and storage_identity_rbac.bicep's grants are for the Function App's
// own identity, not the Event Grid System Topic's.

// Storage Queue Data Message Sender: lets an identity enqueue messages without granting
// read/peek/dequeue/delete rights.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles#storage-queue-data-message-sender
var storageQueueDataMessageSenderRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'c6a89b2d-59bc-44d0-9896-0f6e12d7b80a')

resource storageAccount 'Microsoft.Storage/storageAccounts@2025-06-01' existing = {
  name: storageAccountName
}

resource queueSenderRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: storageAccount
  name: guid(storageAccount.id, principalId, storageQueueDataMessageSenderRoleDefinitionId)
  properties: {
    roleDefinitionId: storageQueueDataMessageSenderRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}

output roleAssignmentId string = queueSenderRoleAssignment.id
