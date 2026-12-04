targetScope = 'resourceGroup'

@description('Full ARM resource ID of the Azure DNS zone to grant access to.')
param dnsZoneResourceId string

@description('Object ID of the managed identity that needs DNS-01 challenge access to this zone.')
param principalId string

// DNS Zone Contributor: create/read/delete record sets (TXT records for ACME
// DNS-01 challenges) within this zone only.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles#dns-zone-contributor
var dnsZoneContributorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'befefa01-2a29-4197-83a8-272ff33ce314')

resource dnsZone 'Microsoft.Network/dnsZones@2023-07-01-preview' existing = {
  name: last(split(dnsZoneResourceId, '/'))
}

resource dnsZoneRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: dnsZone
  name: guid(dnsZone.id, principalId, dnsZoneContributorRoleDefinitionId)
  properties: {
    roleDefinitionId: dnsZoneContributorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
