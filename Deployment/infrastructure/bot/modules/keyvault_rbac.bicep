targetScope = 'resourceGroup'

@description('Name of the Key Vault where the Function App identity needs certificate access.')
param keyVaultName string

@description('Object ID of the managed identity assigned to the Function App.')
param principalId string

var keyVaultCertificatesOfficerRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'a4417e6f-fecd-4de8-b567-7b0420556985')

// Key Vault Secrets Officer: "Key Vault Certificates Officer" above only grants
// Microsoft.KeyVault/vaults/certificatecas/*, certificates/*, and certificatecontacts/write — it
// does NOT include secrets/setSecret/action (confirmed against the built-in role definition),
// even though a certificate's private material is stored as a secret internally. That's fine for
// everything the ACME/certificate side does (it only ever calls the Certificates data-plane
// endpoints), but EntraCredentialActivities.RotateCredentialActivity calls
// SecretClient.SetSecretAsync directly (mirroring rotated Entra client secrets into Key Vault as
// entra-{appId}), which needs this role.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles/security#key-vault-secrets-officer
var keyVaultSecretsOfficerRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'b86a8fe4-44ce-4948-aee5-eccb2c155cd7')

// Key Vault Contributor: a management-plane role that grants Microsoft.KeyVault/vaults/Deployment/action
// and nothing else useful here (it does NOT grant read/write access to secrets, keys, or
// certificates inside the vault — that's the data-plane "Key Vault Certificates Officer" role
// above). AzureAppServiceDistributor creates a Microsoft.Web/certificates resource (in the
// target site's own resource group) that references this vault via KeyVaultId — ARM requires
// the identity performing that "linked resource" write to hold Deployment/action on the vault being
// linked to, or the write fails with LinkedAuthorizationFailed, even though the identity already
// has full rights to create the Microsoft.Web/certificates resource itself.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles#key-vault-contributor
var keyVaultContributorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'f25e0fa2-a7c8-4377-a976-54943a77a395')

resource keyVault 'Microsoft.KeyVault/vaults@2025-05-01' existing = {
  name: keyVaultName
}

resource keyVaultRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: keyVault
  name: guid(keyVault.id, principalId, keyVaultCertificatesOfficerRoleDefinitionId)
  properties: {
    roleDefinitionId: keyVaultCertificatesOfficerRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}

resource keyVaultSecretsOfficerRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: keyVault
  name: guid(keyVault.id, principalId, keyVaultSecretsOfficerRoleDefinitionId)
  properties: {
    roleDefinitionId: keyVaultSecretsOfficerRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}

resource keyVaultDeployRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: keyVault
  name: guid(keyVault.id, principalId, keyVaultContributorRoleDefinitionId)
  properties: {
    roleDefinitionId: keyVaultContributorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
