targetScope = 'resourceGroup'

@description('Full ARM resource ID of the subnet used by an Application Gateway\'s IP configuration.')
param subnetResourceId string

@description('Object ID of the managed identity that needs "join" permission on this subnet.')
param principalId string

// Network Contributor scoped to just this subnet (not the whole VNet) — the narrowest built-in
// role that includes Microsoft.Network/virtualNetworks/subnets/join/action, which Azure's
// Application Gateway resource provider requires on every PUT of a gateway resource whose
// gatewayIPConfigurations reference this subnet, even when the IP configuration itself isn't
// changing. See modules/applicationgateway_rbac.bicep and https://aka.ms/agsubnetjoin for why
// this separate grant (on top of the gateway-scoped grant) is needed at all.
var networkContributorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4d97b98b-1d4f-4787-a291-c67834d212e7')

resource subnet 'Microsoft.Network/virtualNetworks/subnets@2024-05-01' existing = {
  name: '${split(subnetResourceId, '/')[8]}/${split(subnetResourceId, '/')[10]}'
}

resource subnetRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: subnet
  name: guid(subnet.id, principalId, networkContributorRoleDefinitionId)
  properties: {
    roleDefinitionId: networkContributorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
