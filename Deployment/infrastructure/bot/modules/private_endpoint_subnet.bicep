// Creates the Enterprise private endpoint subnet inside the customer's EXISTING virtual network,
// with a network security group and a route table attached. Only deployed when
// enterprise.network.privateEndpointSubnetAddressPrefix is set, which means "this subnet does not
// exist yet: create it". Deployment/Deploy.ps1 -Enterprise's preflight clears that prefix again
// when the subnet already exists, and the portal's Enterprise form only sets it when the user picks
// "Create a new subnet", because a PUT on an existing subnet would replace its properties (and drop
// an NSG or route table the platform team attached).
//
// Deployed into the VNet's own resource group (possibly another subscription), so the NSG and the
// route table live next to the VNet, not with AutoCert's resources. The deploying identity needs
// Network Contributor there.
targetScope = 'resourceGroup'

@description('Azure region of the virtual network; a new NSG and route table are created here.')
param location string

@description('Name of the existing virtual network in this resource group.')
param vnetName string

@description('Name of the subnet to create.')
param subnetName string

@description('Address range for the new subnet, in CIDR notation, inside the VNet\'s address space and not overlapping another subnet. /28 or larger: five private endpoints plus the five addresses Azure reserves.')
param addressPrefix string

@description('Name of the network security group attached to the subnet, in this resource group.')
param nsgName string

@description('True when nsgName already exists: it is attached as it is, never modified (a PUT would replace its rules). False creates it with Azure\'s default rules only.')
param nsgExists bool = false

@description('Name of the route table attached to the subnet, in this resource group.')
param routeTableName string

@description('True when routeTableName already exists: it is attached as it is, never modified. False creates it empty, for the platform team to add routes to.')
param routeTableExists bool = false

param nsgTags object = {}
param routeTableTags object = {}

resource vnet 'Microsoft.Network/virtualNetworks@2024-05-01' existing = {
  name: vnetName
}

// No custom rules: Azure's defaults allow inbound traffic from the virtual network (which includes
// peered networks and on-premises ranges learned through a gateway) and deny inbound traffic from
// the internet, which is what private endpoints need.
resource newNsg 'Microsoft.Network/networkSecurityGroups@2024-05-01' = if (!nsgExists) {
  name: nsgName
  location: location
  tags: nsgTags
  properties: {}
}

resource newRouteTable 'Microsoft.Network/routeTables@2024-05-01' = if (!routeTableExists) {
  name: routeTableName
  location: location
  tags: routeTableTags
  properties: {}
}

resource subnet 'Microsoft.Network/virtualNetworks/subnets@2024-05-01' = {
  parent: vnet
  name: subnetName
  properties: {
    addressPrefix: addressPrefix
    networkSecurityGroup: {
      id: resourceId('Microsoft.Network/networkSecurityGroups', nsgName)
    }
    routeTable: {
      id: resourceId('Microsoft.Network/routeTables', routeTableName)
    }
    // Enabled, so the attached NSG and route table also apply to the private endpoints' traffic;
    // with Disabled, Azure would ignore both for it.
    privateEndpointNetworkPolicies: 'Enabled'
    privateLinkServiceNetworkPolicies: 'Enabled'
  }
  dependsOn: [
    newNsg
    newRouteTable
  ]
}

output subnetResourceId string = subnet.id
output nsgResourceId string = resourceId('Microsoft.Network/networkSecurityGroups', nsgName)
output routeTableResourceId string = resourceId('Microsoft.Network/routeTables', routeTableName)
