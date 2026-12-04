targetScope = 'resourceGroup'

@description('Location of the Event Grid System Topic and Event Grid Subscription. Must match the Key Vault\'s location.')
param location string

@description('Name of the Event Grid System Topic to create on the Key Vault.')
param systemTopicName string

@description('Name of the Event Grid Subscription that forwards KV events to the Function App.')
param subscriptionName string

@description('Name of the Key Vault this subscription observes. Must live in this resource group.')
param keyVaultName string

@description('Subscription id containing the Function App.')
param functionAppSubscriptionId string

@description('Resource group containing the Function App.')
param functionAppResourceGroup string

@description('Name of the Function App.')
param functionAppName string

@description('Name of the Function inside the Function App that receives Event Grid deliveries. Matches the [Function(...)] attribute value.')
param functionName string

resource keyVault 'Microsoft.KeyVault/vaults@2025-05-01' existing = {
  name: keyVaultName
}

resource systemTopic 'Microsoft.EventGrid/systemTopics@2024-06-01-preview' = {
  name: systemTopicName
  location: location
  properties: {
    source: keyVault.id
    topicType: 'Microsoft.KeyVault.vaults'
  }
}

// The Event Grid extension for Azure Functions exposes a system key called
// "eventgrid_extension". The webhook endpoint format is documented at
// https://learn.microsoft.com/azure/azure-functions/functions-bindings-event-grid-trigger
var functionHostResourceId = resourceId(functionAppSubscriptionId, functionAppResourceGroup, 'Microsoft.Web/sites/host', functionAppName, 'default')
var eventGridSystemKey = listKeys(functionHostResourceId, '2023-01-01').systemKeys.eventgrid_extension
var deliveryEndpoint = 'https://${functionAppName}.azurewebsites.net/runtime/webhooks/eventgrid?functionName=${functionName}&code=${eventGridSystemKey}'

resource subscription 'Microsoft.EventGrid/systemTopics/eventSubscriptions@2024-06-01-preview' = {
  parent: systemTopic
  name: subscriptionName
  properties: {
    destination: {
      endpointType: 'WebHook'
      properties: {
        endpointUrl: deliveryEndpoint
        maxEventsPerBatch: 1
        preferredBatchSizeInKilobytes: 64
      }
    }
    filter: {
      includedEventTypes: [
        'Microsoft.KeyVault.SecretNewVersionCreated'
        'Microsoft.KeyVault.CertificateNewVersionCreated'
      ]
    }
    eventDeliverySchema: 'EventGridSchema'
    retryPolicy: {
      maxDeliveryAttempts: 24
      eventTimeToLiveInMinutes: 1440
    }
  }
}

output systemTopicResourceId string = systemTopic.id
output systemTopicName string = systemTopic.name
output subscriptionResourceId string = subscription.id
output subscriptionName string = subscription.name
