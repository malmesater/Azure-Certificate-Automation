targetScope = 'resourceGroup'

@description('Full ARM resource ID of the Azure Application Gateway to grant certificate-push access to.')
param applicationGatewayResourceId string

@description('Object ID of the managed identity that needs to push certificates to this gateway.')
param principalId string

// Network Contributor: broad, but this is the narrowest built-in role that covers a full GET +
// PUT of a Microsoft.Network/applicationGateways resource (AzureApplicationGatewayDistributor
// fetches the whole gateway, mutates its sslCertificates collection, then PUTs the entire
// resource back — see AzureApplicationGatewayDistributor.cs). Unlike frontdoor_rbac.bicep's CDN
// Profile Contributor grant, there is no narrower "manage this one gateway's SSL certificates"
// role in Azure's built-in role catalog. This CAN still be scoped to the gateway resource ITSELF
// rather than its whole resource group — Application Gateway's SSL certificates are a property
// of the gateway resource, not a separate child/sibling resource, so a role assignment scoped to
// just the gateway is sufficient.
// Role GUID recalled from documentation, not verified against a live subscription (this
// deployment never runs `az` against the user's tenant) — confirm with
// `az role definition list --name "Network Contributor"` before the first deploy.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles#network-contributor
var networkContributorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4d97b98b-1d4f-4787-a291-c67834d212e7')

// API version matches what Azure.ResourceManager.Network (referenced by AzureApplicationGatewayDistributor) actually calls.
resource applicationGateway 'Microsoft.Network/applicationGateways@2024-05-01' existing = {
  name: last(split(applicationGatewayResourceId, '/'))
}

resource applicationGatewayRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: applicationGateway
  name: guid(applicationGateway.id, principalId, networkContributorRoleDefinitionId)
  properties: {
    roleDefinitionId: networkContributorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}

// Azure's Application Gateway resource provider ALSO validates "join" permission on the subnet
// referenced by the gateway's IP configuration on EVERY PUT of the gateway resource — even one
// that only changes SSL certificates and doesn't touch gatewayIPConfigurations at all. This is a
// separate authorization check against the VNet/subnet resource, not covered by Network
// Contributor scoped to the gateway itself above. Without it, every distribution attempt fails
// with a 409 "ApplicationGatewayInsufficientPermissionOnSubnet" error.
// https://aka.ms/agsubnetjoin
//
// This CANNOT be resolved automatically from the gateway's own properties here — a role
// assignment's `scope`/`name` (like a module's `scope`) must be calculable before the deployment
// starts, so it can't depend on a live GET of `applicationGateway.properties...` within this same
// deployment (Bicep raises BCP120 for that). That's why appgw.settings.json's vnetName/subnetName
// fields exist: they're plain strings the top-level azuredeploy.bicep turns into
// applicationGatewaySubnetResourceIds, which drives a SEPARATE
// applicationGatewaySubnetRoleAssignments module loop (scoped to the subnet's own resource group,
// which may differ from the gateway's) — see azuredeploy.bicep and
// modules/applicationgateway_subnet_rbac.bicep. If a gateway's settings entry omits
// vnetName/subnetName, no subnet grant is made here at all — grant "Network Contributor" on that
// subnet to the Function App's identity manually instead (see docs/setup/application-gateways/access.md).
