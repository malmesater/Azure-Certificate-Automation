targetScope = 'resourceGroup'

@description('Name of the EXISTING Key Vault to write the secret into.')
param keyVaultName string

@description('Name of the secret to create/update.')
param secretName string

@secure()
@description('Value of the secret.')
param secretValue string

resource keyVault 'Microsoft.KeyVault/vaults@2025-05-01' existing = {
  name: keyVaultName
}

resource secret 'Microsoft.KeyVault/vaults/secrets@2025-05-01' = {
  parent: keyVault
  name: secretName
  properties: {
    value: secretValue
  }
}
