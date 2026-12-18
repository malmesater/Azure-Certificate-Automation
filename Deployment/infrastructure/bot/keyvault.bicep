targetScope = 'resourceGroup'

// New-vault-only Key Vault stack, split out of azuredeploy.bicep so a newly-created vault can be
// placed in its own resource group/subscription independently of compute (see Deployment/infrastructure/main.bicep's
// placement.keyVault). Deployment/infrastructure/main.bicep only invokes this module when keyVault.createNew is true
// — the "reference an EXISTING vault" path stays a pure resourceId() computation in main.bicep,
// exactly as it was in azuredeploy.bicep before this split.
//
// Deliberately just the vault resource — no RBAC, no diagnostics, no private endpoint. Those all
// apply equally to a newly-created vault AND a bring-your-own EXISTING one (Enterprise mode's
// vault diagnostics/private endpoint and every mode's RBAC grant are unconditional on createNew),
// so they have to be issued from whichever file already handles BOTH cases uniformly — that's
// Deployment/infrastructure/bot/azuredeploy.bicep, cross-scoped to the vault's own resource group via
// `scope: resourceGroup(split(keyVaultResourceId, '/')[2], split(keyVaultResourceId, '/')[4])`,
// unchanged from how the existing-vault case already worked before this split.

@description('Azure region for the Key Vault. Always the same region as the rest of this deployment — placement only changes which resource group/subscription this vault lands in, never the region.')
param location string

@description('Name of the new Key Vault.')
param keyVaultName string

@description('Tags to apply to the Key Vault (tagsByResource[\'Microsoft.KeyVault/vaults\']).')
param tags object = {}

@description('Key Vault SKU name. Resolved by the caller: enterprise.dataProtection.keyVaultSku in Enterprise mode, the top-level keyVaultSkuName parameter otherwise.')
@allowed([
  'standard'
  'premium'
])
param keyVaultSkuName string = 'standard'

@description('Enterprise deployment mode (Phase 20). Only the individual settings this file needs are threaded through as their own parameters below, rather than the whole enterprise object, to keep this file\'s surface small and independent of Deployment/infrastructure/bot/azuredeploy.bicep\'s enterpriseSettingsType.')
param isEnterprise bool = false

@description('Soft-delete retention in days. Enterprise mode only — enterprise.dataProtection.softDeleteRetentionInDays.')
param softDeleteRetentionInDays int = 90

@description('IRREVERSIBLE once true. Enterprise mode only — see settings/enterprise.settings.json\'s dataProtection._comment. Deployment/Deploy.ps1 refuses to proceed with this true unless -AcceptPurgeProtection was also passed.')
param enablePurgeProtection bool = true

resource keyVault 'Microsoft.KeyVault/vaults@2025-05-01' = {
  name: keyVaultName
  location: location
  tags: tags
  properties: union(
    {
      tenantId: subscription().tenantId
      sku: {
        family: 'A'
        name: keyVaultSkuName
      }
      enableRbacAuthorization: true
    },
    isEnterprise ? {
      enableSoftDelete: true
      softDeleteRetentionInDays: softDeleteRetentionInDays
      // Key Vault's API never accepts false here, not even when creating a new vault ("The property
      // enablePurgeProtection cannot be set to false"): the only valid values are true or leaving
      // the property out. So "off" sends null (omitted), which creates a vault without purge
      // protection, and leaves an existing vault that already has it unchanged (it cannot be
      // turned off).
      enablePurgeProtection: enablePurgeProtection ? true : null
      publicNetworkAccess: 'Disabled'
      networkAcls: {
        bypass: 'AzureServices'
        defaultAction: 'Deny'
      }
    } : {}
  )
}

output keyVaultResourceId string = keyVault.id
output keyVaultName string = keyVault.name
