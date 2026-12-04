targetScope = 'resourceGroup'

@description('Azure region for the private endpoint. Should match the target resource\'s region.')
param location string

@description('Name of the private endpoint resource.')
param name string

@description('Full ARM resource ID of the resource this private endpoint connects to (the Function App, Key Vault, or storage account). Can live in a different resource group or subscription than this deployment — Private Link supports that natively, the private endpoint itself is what needs to live next to the subnet.')
param targetResourceId string

@description('Private Link sub-resource group ID(s) for the target resource type, e.g. [\'sites\'] for a Function App, [\'vault\'] for Key Vault, [\'blob\']/[\'queue\']/[\'table\'] for a storage account. Exactly one target resource per private endpoint; almost always a single-element array.')
param groupIds string[]

@description('Full ARM resource ID of the subnet this private endpoint\'s NIC is attached to. Private endpoint network policies should be disabled on this subnet.')
param subnetResourceId string

@description('Full ARM resource ID of the Private DNS zone to register this endpoint\'s IP in. Empty (default) skips the privateDnsZoneGroup entirely — use this when an Azure Policy DeployIfNotExists assignment owns DNS registration instead (enterprise.settings.json privateDnsZones.mode: "policy").')
param privateDnsZoneResourceId string = ''

@description('Tags to apply.')
param tags object = {}

var hasDnsZone = !empty(privateDnsZoneResourceId)

resource privateEndpoint 'Microsoft.Network/privateEndpoints@2024-05-01' = {
  name: name
  location: location
  tags: tags
  properties: {
    subnet: {
      id: subnetResourceId
    }
    privateLinkServiceConnections: [
      {
        name: name
        properties: {
          privateLinkServiceId: targetResourceId
          groupIds: groupIds
        }
      }
    ]
  }
}

// Registers the endpoint's private IP in the zone automatically, keeping it in sync as the
// endpoint's IP changes (e.g. across a redeploy). Skipped when privateDnsZoneResourceId is empty
// — see enterprise.settings.json privateDnsZones.mode's "policy" option, where an Azure Policy
// DeployIfNotExists assignment creates this same nested resource on the platform's behalf instead.
resource privateDnsZoneGroup 'Microsoft.Network/privateEndpoints/privateDnsZoneGroups@2024-05-01' = if (hasDnsZone) {
  parent: privateEndpoint
  name: 'default'
  properties: {
    privateDnsZoneConfigs: [
      {
        name: last(split(privateDnsZoneResourceId, '/'))
        properties: {
          privateDnsZoneId: privateDnsZoneResourceId
        }
      }
    ]
  }
}

output resourceId string = privateEndpoint.id
output name string = privateEndpoint.name
