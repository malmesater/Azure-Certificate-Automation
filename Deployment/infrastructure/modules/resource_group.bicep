targetScope = 'subscription'

// Small subscription-scope wrapper around a single resource group, so Deployment/infrastructure/main.bicep can
// create one via a module deployed with `scope: subscription(subscriptionId)` — the only way to
// create a resource group in a DIFFERENT subscription than the one `az deployment sub create`
// itself targets (a plain top-level `resource ... 'Microsoft.Resources/resourceGroups'` declaration
// always lands in the deployment's own subscription). Used identically for same-subscription
// placements too, so main.bicep has exactly one code path for "ensure this resource group exists"
// regardless of which subscription it resolves to — see main.bicep's placement resolution.

@description('Name of the resource group to create.')
param name string

@description('Azure region for the resource group.')
param location string

@description('Tags to apply to the resource group.')
param tags object = {}

resource rg 'Microsoft.Resources/resourceGroups@2021-04-01' = {
  name: name
  location: location
  tags: tags
}

output id string = rg.id
output name string = rg.name
