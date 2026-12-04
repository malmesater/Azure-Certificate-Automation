targetScope = 'resourceGroup'

@description('Location of the Event Grid System Topic. Must match the Key Vault\'s location.')
param location string

@description('Name of the Event Grid System Topic to create on the Key Vault.')
param systemTopicName string

@description('Name of the Event Grid Subscription that forwards KV events to the Storage Queue.')
param subscriptionName string

@description('Name of the Key Vault this subscription observes. Must live in this resource group.')
param keyVaultName string

@description('Full ARM resource ID of the Storage account holding the destination queue. Can live in a different resource group or subscription than the Key Vault — Event Grid\'s Storage Queue destination supports that natively.')
param storageAccountResourceId string

@description('Name of the pre-existing Storage Queue events are delivered to — created by the caller alongside the storage account (see azuredeploy.bicep\'s eventGridQueueName). This module never creates it, only grants access to it.')
param queueName string

@description('How long a delivered event stays in the destination queue before Storage auto-expires it, in seconds.')
param queueMessageTimeToLiveInSeconds int = 86400

resource keyVault 'Microsoft.KeyVault/vaults@2025-05-01' existing = {
  name: keyVaultName
}

// System-assigned identity: Event Grid supports identity-based delivery to a handful of
// destination types — Storage Queue among them — as an alternative to the anonymous
// webhook path modules/event_grid_subscription.bicep uses. That's what makes this bridge
// private-endpoint compatible: a webhook can never reach a Function App whose
// publicNetworkAccess is 'Disabled', but a Storage Queue write reaches the account over its own
// queue private endpoint instead.
resource systemTopic 'Microsoft.EventGrid/systemTopics@2024-06-01-preview' = {
  name: systemTopicName
  location: location
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    source: keyVault.id
    topicType: 'Microsoft.KeyVault.vaults'
  }
}

resource subscription 'Microsoft.EventGrid/systemTopics/eventSubscriptions@2024-06-01-preview' = {
  parent: systemTopic
  name: subscriptionName
  properties: {
    deliveryWithResourceIdentity: {
      identity: {
        type: 'SystemAssigned'
      }
      destination: {
        endpointType: 'StorageQueue'
        properties: {
          resourceId: storageAccountResourceId
          queueName: queueName
          queueMessageTimeToLiveInSeconds: queueMessageTimeToLiveInSeconds
        }
      }
    }
    filter: {
      includedEventTypes: [
        'Microsoft.KeyVault.SecretNewVersionCreated'
        'Microsoft.KeyVault.CertificateNewVersionCreated'
        // Key Vault's own near-expiry signal (Phase 20 step 20.6) — fired at a threshold Key
        // Vault controls internally, not the same as AutoCert__RenewBeforeExpiry (a
        // percentage of the certificate's lifetime, not a fixed day count), so this is a
        // best-effort safety net rather than a precise mirror of the app's own renewal-window
        // logic. KeyVaultSecretNewVersionQueueHandler logs it as a warning (never schedules
        // distribution for it); modules/alerts.bicep alerts on that log line. Deliberately only
        // added to this queue bridge, not the standard webhook one
        // (modules/event_grid_subscription.bicep) — alerts.bicep only exists in Enterprise mode.
        'Microsoft.KeyVault.CertificateNearExpiry'
      ]
    }
    eventDeliverySchema: 'EventGridSchema'
    retryPolicy: {
      maxDeliveryAttempts: 24
      eventTimeToLiveInMinutes: 1440
    }
  }
  // The RBAC grant this identity needs on the destination storage account (Storage Queue Data
  // Message Sender) is created by a separate module — modules/eventgrid_queue_rbac.bicep, invoked
  // from azuredeploy.bicep with this module's systemTopicPrincipalId output — because ARM requires
  // a role assignment's scope to match its own template's deployment scope, and this module is
  // scoped to the Key Vault's resource group while the storage account lives in the bot's own.
  // That grant can only be created AFTER this subscription exists (it needs the principal ID this
  // resource creates), so Event Grid's first delivery attempt(s) may race it. The retry policy
  // above tolerates that: 24 attempts over 24 hours comfortably outlasts any realistic Entra
  // role-assignment propagation delay.
}

output systemTopicResourceId string = systemTopic.id
output systemTopicName string = systemTopic.name
output systemTopicPrincipalId string = systemTopic.identity.principalId
output subscriptionResourceId string = subscription.id
output subscriptionName string = subscription.name
