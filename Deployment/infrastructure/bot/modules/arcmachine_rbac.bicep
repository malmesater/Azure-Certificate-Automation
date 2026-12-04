targetScope = 'resourceGroup'

@description('Full ARM resource ID of the Azure Arc-enabled machine to grant run-command access to.')
param arcMachineResourceId string

@description('Object ID of the managed identity that needs to invoke run commands on this machine.')
param principalId string

// Azure Connected Machine Resource Administrator: manage a Microsoft.HybridCompute/machines
// resource and everything nested under it, including runCommands — AzureArcLinuxDistributor
// invokes Microsoft.HybridCompute/machines/runCommands/write to remotely trigger the
// certificate-renewal script already installed on the box. Scoped to the machine itself, not the
// resource group — runCommands are true children of the machine resource (same relationship as
// Front Door's secrets/customDomains being children of the profile), so there's no need to go
// wider. Role GUID recalled from documentation, not verified against a live subscription (this
// deployment never runs `az` against the user's tenant) — confirm with
// `az role definition list --name "Azure Connected Machine Resource Administrator"` before the
// first deploy, and check whether a narrower built-in role covering only run-command write exists
// by the time you read this (none did as of writing).
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles/hybrid-multicloud#azure-connected-machine-resource-administrator
var connectedMachineResourceAdministratorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'cd570a14-e51a-42ad-bac8-bafd67325302')

// API version matches what Azure.ResourceManager.HybridCompute 1.1.0-beta.2 (referenced by
// AzureArcLinuxDistributor for its runCommands calls) actually calls — see that package's own
// note on why it's a prerelease/preview API version, not a stable one.
resource arcMachine 'Microsoft.HybridCompute/machines@2024-07-31-preview' existing = {
  name: last(split(arcMachineResourceId, '/'))
}

resource arcMachineRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: arcMachine
  name: guid(arcMachine.id, principalId, connectedMachineResourceAdministratorRoleDefinitionId)
  properties: {
    roleDefinitionId: connectedMachineResourceAdministratorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
