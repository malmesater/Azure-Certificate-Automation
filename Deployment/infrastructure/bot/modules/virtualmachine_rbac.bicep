targetScope = 'resourceGroup'

@description('Full ARM resource ID of the Azure Virtual Machine to grant run-command access to.')
param virtualMachineResourceId string

@description('Object ID of the managed identity that needs to invoke run commands on this machine.')
param principalId string

// Virtual Machine Contributor: manage a Microsoft.Compute/virtualMachines resource and everything
// nested under it, including runCommands — AzureVirtualMachineLinuxDistributor /
// AzureVirtualMachineWindowsDistributor invoke Microsoft.Compute/virtualMachines/runCommands/*
// to remotely trigger the certificate-renewal script already installed on the box, via the
// managed VM Run Command API. Scoped to the VM itself, not the resource group — runCommands are
// true children of the VM resource (same relationship as Arc's runCommands being children of
// Microsoft.HybridCompute/machines), so there's no need to go wider.
//
// NOTE: this is broader than strictly necessary — Virtual Machine Contributor grants full
// read/write/delete on the VM resource itself (size, extensions, disks, etc.), not just
// Run Command access. A custom role scoped to just
// Microsoft.Compute/virtualMachines/runCommands/* (write/read/delete) plus
// Microsoft.Compute/virtualMachines/read would be tighter. Virtual Machine Contributor is used
// here for simplicity and consistency with how the Arc equivalent (arcmachine_rbac.bicep) also
// uses a similarly-scoped built-in role rather than a custom one — worth revisiting later.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles/compute#virtual-machine-contributor
var virtualMachineContributorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '9980e02c-c2be-4d73-94e8-173b1dc7cf3c')

resource virtualMachine 'Microsoft.Compute/virtualMachines@2024-07-01' existing = {
  name: last(split(virtualMachineResourceId, '/'))
}

resource virtualMachineRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: virtualMachine
  name: guid(virtualMachine.id, principalId, virtualMachineContributorRoleDefinitionId)
  properties: {
    roleDefinitionId: virtualMachineContributorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
