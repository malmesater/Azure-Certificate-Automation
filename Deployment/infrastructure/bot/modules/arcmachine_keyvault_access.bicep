targetScope = 'resourceGroup'

@description('Name of the bot\'s own Key Vault to grant the Arc machine\'s identity read access to.')
param keyVaultName string

@description('Object ID of the Arc machine\'s own managed identity (NOT the bot\'s identity — this is the opposite direction from every other RBAC module in this repo: the machine reads the certificate itself, via agents/nginx or agents/apache2\'s renew-cert.sh, rather than the bot importing it into an ARM resource).')
param principalId string

// Key Vault Secrets User: read-only data-plane access to secret VALUES (the PFX-format
// certificate is stored as a Key Vault secret, not just a certificate object) — nothing else.
// This is what lets the script running on the Arc machine itself (not the bot) pull the
// certificate directly, via `az keyvault secret show` under its own managed identity.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles/security#key-vault-secrets-user
var keyVaultSecretsUserRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')

resource keyVault 'Microsoft.KeyVault/vaults@2025-05-01' existing = {
  name: keyVaultName
}

resource arcMachineKeyVaultRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: keyVault
  name: guid(keyVault.id, principalId, keyVaultSecretsUserRoleDefinitionId)
  properties: {
    roleDefinitionId: keyVaultSecretsUserRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
