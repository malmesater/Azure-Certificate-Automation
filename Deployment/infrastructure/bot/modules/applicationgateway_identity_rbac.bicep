targetScope = 'resourceGroup'

@description('Full ARM resource ID of the Application Gateway\'s OWN user-assigned managed identity (Microsoft.ManagedIdentity/userAssignedIdentities) — NOT the gateway resource itself.')
param identityResourceId string

@description('Object ID of the bot\'s managed identity that needs to PUT the gateway despite it carrying this linked identity.')
param principalId string

// Managed Identity Operator grants Microsoft.ManagedIdentity/userAssignedIdentities/*/assign/action,
// which Azure's Application Gateway resource provider re-validates on EVERY PUT of a gateway that
// carries a linked user-assigned identity — even a PUT (like AzureApplicationGatewayDistributor's
// SSL-certificate update) that never touches the identity block at all. Without this grant,
// distribution fails with 'LinkedAuthorizationFailed' despite the bot already holding Network
// Contributor on the gateway itself (modules/applicationgateway_rbac.bicep) — a separate resource
// (the identity, not the gateway), so a separate role assignment. See
// docs/setup/application-gateways/access.md for the full story and the manual fallback for
// entries that omit identityName.
// Role GUID verified against a live subscription via `az role definition list --name "Managed
// Identity Operator"` (2026-09-28) — unlike the "CDN Profile Contributor" GUID noted elsewhere in
// this repo, which was only recalled from documentation.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles#managed-identity-operator
var managedIdentityOperatorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'f1a07417-d97a-45cb-824c-7a7467783830')

resource gatewayIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' existing = {
  name: last(split(identityResourceId, '/'))
}

resource identityRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: gatewayIdentity
  name: guid(gatewayIdentity.id, principalId, managedIdentityOperatorRoleDefinitionId)
  properties: {
    roleDefinitionId: managedIdentityOperatorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
