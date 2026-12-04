targetScope = 'resourceGroup'

@description('Name of the Key Vault (in THIS resource group) the distribution target reads certificate secrets from — the bot\'s own vault, or a managedKeyVaults vault listed in that target\'s own "keyVaults".')
param keyVaultName string

@description('Where the target\'s identity lives. User-assigned: the identity resource itself (Microsoft.ManagedIdentity/userAssignedIdentities). System-assigned: the target resource that carries it (e.g. the API Management service or Container Apps Managed Environment). Never the bot\'s own identity.')
param identitySourceResourceId string

@description('True when identitySourceResourceId is a resource with a SYSTEM-assigned identity rather than a user-assigned identity resource.')
param systemAssigned bool = false

@description('API version used to read identitySourceResourceId. Only consulted when systemAssigned is true.')
param systemAssignedApiVersion string = ''

// Key Vault Secrets User for a distribution TARGET's own identity (the grantee here is NOT the
// bot): with the keyVaultReference certificate source, the target links to the certificate's
// secret and reads it itself — an Application Gateway, an API Management service, a Container Apps
// Managed Environment, or an AKS cluster's workload identity (via the Secrets Store CSI driver).
// The role assignment is scoped to a vault this deployment already grants roles on
// (modules/keyvault_rbac.bicep), so nothing beyond what the deployment already needs is required;
// the target's identity is only the grantee, read here to resolve its principalId.
//
// Which vaults a target gets is decided by the caller (azuredeploy.bicep): always the bot's own
// vault, plus only the managedKeyVaults vaults the target's settings entry lists in "keyVaults", so
// a vault dedicated to one target is never readable by another.
// Role GUID verified against a live subscription via `az role definition list --name "Key Vault
// Secrets User"` (2026-10-05).
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles/security#key-vault-secrets-user
var keyVaultSecretsUserRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')

// One read either way: a user-assigned identity resource exposes properties.principalId, a resource
// with a system-assigned identity exposes identity.principalId (null if no identity is enabled,
// which fails the role assignment below with a clear "principalId" error).
var identitySource = reference(identitySourceResourceId, systemAssigned ? systemAssignedApiVersion : '2023-01-31', 'Full')
var principalId = systemAssigned ? identitySource.identity.principalId : identitySource.properties.principalId

resource keyVault 'Microsoft.KeyVault/vaults@2025-05-01' existing = {
  name: keyVaultName
}

resource keyVaultRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: keyVault
  // Keyed on the identity source's resource ID rather than its principalId: a role assignment's
  // name must be computable at deployment start, and principalId is only known once it's read.
  // Same formula the 1.1.0 Application Gateway-only module used, so assignments it already created
  // are updated in place rather than duplicated (which ARM would reject as RoleAssignmentExists).
  name: guid(keyVault.id, identitySourceResourceId, keyVaultSecretsUserRoleDefinitionId)
  properties: {
    roleDefinitionId: keyVaultSecretsUserRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
