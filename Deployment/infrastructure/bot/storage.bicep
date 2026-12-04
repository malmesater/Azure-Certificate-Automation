targetScope = 'resourceGroup'

// Storage Account stack, split out of azuredeploy.bicep so it can be placed in its own resource
// group/subscription independently of compute (see Deployment/infrastructure/main.bicep's placement.storage). Holds
// only the account and its native child resources (blob/table/queue services, containers, tables)
// — RBAC, diagnostics and private endpoints deliberately stay in Deployment/infrastructure/bot/azuredeploy.bicep
// instead of living here. Three reasons, mirroring how Key Vault's existing-vault case already
// works today:
//   1. RBAC needs the Function App's own principal ID, which for the default system-assigned
//      identity does not exist until the Function App resource itself is created — a module that
//      creates the storage account can never also grant that identity access to it.
//   2. Enterprise mode's private endpoints deploy into the COMPUTE resource group (the network
//      integration lives there), not the target resource's — see azuredeploy.bicep's own comment
//      on functionAppPrivateEndpoint and friends.
//   3. Keeping RBAC/diagnostics issued from the consumer side, cross-scoped via
//      `scope: resourceGroup(split(id, '/')[2], split(id, '/')[4])`, is the exact pattern this
//      repo already uses for Key Vault (existingKeyVaultRoleAssignment/keyVaultDiagnostics) — this
//      file just lets storage use the same pattern instead of inventing a second one.

@description('Azure region for the Storage account. Always the same region as the rest of this deployment — placement only changes which resource group/subscription this account lands in, never the region.')
param location string

@description('Name of the Storage account.')
param storageAccountName string

@description('Name of the Function App this storage account backs — used only to derive the Flex Consumption deployment package container name (app-package-<functionAppName>), computed identically here and in Deployment/infrastructure/bot/azuredeploy.bicep so both agree on the name regardless of which resource group/subscription each lands in.')
param functionAppName string

@description('Name of the distribution target registry table (Deployment/infrastructure/bot/azuredeploy.bicep\'s registryTableName).')
param registryTableName string

@description('Tags to apply to the Storage account (tagsByResource[\'Microsoft.Storage/storageAccounts\']).')
param tags object = {}

@description('Enterprise deployment mode (Phase 20). Only the individual settings this file needs are threaded through as their own parameters below, rather than the whole enterprise object, to keep this file\'s surface small and independent of Deployment/infrastructure/bot/azuredeploy.bicep\'s enterpriseSettingsType.')
param isEnterprise bool = false

@description('Storage account SKU name. Resolved by the caller: enterprise.dataProtection.storageSku in Enterprise mode, \'Standard_LRS\' otherwise.')
param storageSkuName string = 'Standard_LRS'

@description('Blob/container soft-delete retention in days. Enterprise mode only — enterprise.dataProtection.softDeleteRetentionInDays.')
param softDeleteRetentionInDays int = 90

@description('When true, creates the queueServices child resource and its Event Grid bridge destination queue (Enterprise mode\'s Key Vault event bridge — see Deployment/infrastructure/bot/modules/eventgrid_queue_bridge.bicep). Mirrors azuredeploy.bicep\'s deployEventGridQueueBridge (enableEventGridBridge && isEnterprise).')
param deployEventGridQueueBridge bool = false

@description('Name of the Storage Queue the Event Grid queue bridge delivers to. Fixed rather than settings-driven elsewhere — must match KeyVaultSecretNewVersionQueueHandler.QueueName exactly.')
param eventGridQueueName string = 'kv-secret-new-version-events'

var deploymentStorageContainerName = 'app-package-${toLower(functionAppName)}'
var stateStorageContainerName = 'autocert-state'

resource storageAccount 'Microsoft.Storage/storageAccounts@2025-06-01' = {
  name: storageAccountName
  location: location
  kind: 'StorageV2'
  tags: tags
  sku: {
    name: storageSkuName
  }
  // allowSharedKeyAccess is added via union() rather than set to null on the standard path, so
  // that the property is genuinely absent from the request body there instead of relying on ARM
  // to strip a null — an explicit `true` would silently re-enable shared keys on an account where
  // an operator had turned them off by hand. See azuredeploy.bicep's original comment (this block
  // is lifted from there unchanged).
  properties: union(
    {
      supportsHttpsTrafficOnly: true
      allowBlobPublicAccess: false
      minimumTlsVersion: 'TLS1_2'
    },
    isEnterprise ? {
      allowSharedKeyAccess: false
      publicNetworkAccess: 'Disabled'
      networkAcls: {
        bypass: 'AzureServices'
        defaultAction: 'Deny'
      }
    } : {}
  )

  resource blobServices 'blobServices' = {
    name: 'default'
    properties: union(
      {
        deleteRetentionPolicy: {}
      },
      isEnterprise ? {
        deleteRetentionPolicy: {
          enabled: true
          days: softDeleteRetentionInDays
        }
        containerDeleteRetentionPolicy: {
          enabled: true
          days: softDeleteRetentionInDays
        }
        isVersioningEnabled: true
      } : {}
    )

    resource deploymentContainer 'containers' = {
      name: deploymentStorageContainerName
      properties: {
        publicAccess: 'None'
      }
    }

    resource stateContainer 'containers' = {
      name: stateStorageContainerName
      properties: {
        publicAccess: 'None'
      }
    }
  }

  resource tableServices 'tableServices' = {
    name: 'default'

    resource registryTable 'tables' = {
      name: registryTableName
    }
  }

  // Whole child resource conditional, not just the queue below — see azuredeploy.bicep's original
  // comment: declaring it unconditionally would make the standard deployment's `what-if` report a
  // Modify where this resource has never existed before.
  resource queueServices 'queueServices' = if (deployEventGridQueueBridge) {
    name: 'default'

    resource eventGridQueue 'queues' = {
      name: eventGridQueueName
    }
  }
}

output storageAccountResourceId string = storageAccount.id
output storageAccountName string = storageAccount.name
output primaryBlobEndpoint string = storageAccount.properties.primaryEndpoints.blob
output primaryQueueEndpoint string = storageAccount.properties.primaryEndpoints.queue
output primaryTableEndpoint string = storageAccount.properties.primaryEndpoints.table
output deploymentStorageContainerName string = deploymentStorageContainerName
