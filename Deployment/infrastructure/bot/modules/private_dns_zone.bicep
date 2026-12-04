targetScope = 'resourceGroup'

@description('Name of the Private DNS zone, e.g. privatelink.blob.core.windows.net.')
param name string

@description('Create the zone itself. False when Deployment/Deploy.ps1 -Enterprise\'s preflight already found it — this module then only manages the VNet link, if createLink is true, and leaves the zone itself untouched.')
param createZone bool

@description('Create a virtual network link from this zone to vnetResourceId. False when Deployment/Deploy.ps1 -Enterprise\'s preflight already found the VNet linked (Azure rejects a second link to the same VNet under a different name, so this must stay false whenever a link already exists, however it was created).')
param createLink bool

@description('Full ARM resource ID of the VNet to link.')
param vnetResourceId string

@description('Name for the virtual network link resource, only used when createLink is true.')
param vnetLinkName string

@description('Tags to apply to a newly-created zone. Ignored when createZone is false — an existing, platform-owned zone is never re-tagged by this deployment.')
param tags object = {}

resource zone 'Microsoft.Network/privateDnsZones@2024-06-01' = if (createZone) {
  name: name
  location: 'global'
  tags: tags
}

// Declared by full 'zone/link' name rather than parent: + a symbolic zone reference, so this
// resource does not need its own conditional 'existing' lookup of the zone when createZone is
// false (Bicep cannot ternary between a created and an 'existing'-decorated resource of the same
// type cleanly) — dependsOn below still orders it after zone creation when both happen together.
resource link 'Microsoft.Network/privateDnsZones/virtualNetworkLinks@2024-06-01' = if (createLink) {
  #disable-next-line use-parent-property // Deliberate — see the comment above the resource.
  name: '${name}/${vnetLinkName}'
  location: 'global'
  properties: {
    virtualNetwork: {
      id: vnetResourceId
    }
    registrationEnabled: false
  }
  dependsOn: createZone ? [zone] : []
}

output resourceId string = resourceId('Microsoft.Network/privateDnsZones', name)
