// Creates the Enterprise private endpoint subnet inside the customer's EXISTING virtual network.
// Only deployed when enterprise.network.privateEndpointSubnetAddressPrefix is set, which means
// "this subnet does not exist yet: create it". Deployment/Deploy.ps1 -Enterprise's preflight
// clears that prefix again when the subnet already exists, and the portal's Enterprise form only
// sets it when the user picks "Create a new subnet", because a PUT on an existing subnet would
// replace its properties (and drop an NSG or route table the platform team attached).
//
// Deployed into the VNet's own resource group (possibly another subscription); the deploying
// identity needs Microsoft.Network/virtualNetworks/subnets/write there (Network Contributor).
targetScope = 'resourceGroup'

@description('Name of the existing virtual network in this resource group.')
param vnetName string

@description('Name of the subnet to create.')
param subnetName string

@description('Address range for the new subnet, in CIDR notation, inside the VNet\'s address space and not overlapping another subnet. /28 or larger: five private endpoints plus the five addresses Azure reserves.')
param addressPrefix string

resource vnet 'Microsoft.Network/virtualNetworks@2024-05-01' existing = {
  name: vnetName
}

resource subnet 'Microsoft.Network/virtualNetworks/subnets@2024-05-01' = {
  parent: vnet
  name: subnetName
  properties: {
    addressPrefix: addressPrefix
    privateEndpointNetworkPolicies: 'Disabled'
    privateLinkServiceNetworkPolicies: 'Enabled'
  }
}

output subnetResourceId string = subnet.id
