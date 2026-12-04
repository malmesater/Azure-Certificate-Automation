targetScope = 'resourceGroup'

@description('Full ARM resource ID of the Azure Container App to grant certificate-push access to.')
param containerAppResourceId string

@description('Object ID of the managed identity that needs to push certificates to this app.')
param principalId string

// Generic Contributor, not the built-in "Container Apps Contributor" role — verified 2026-09
// against a live subscription (`az role definition list --name "Container Apps Contributor"`)
// that its actions list is exactly:
//   Microsoft.App/containerApps/*/read, */write, */delete, */action
//   Microsoft.App/managedEnvironments/*/read (+ join/checknameavailability)
// Every one of those is a WILDCARD-IN-THE-MIDDLE pattern (containerApps/*/write), which only
// matches a CHILD operation of the app (e.g. containerApps/revisions/write) — not the bare
// `Microsoft.App/containerApps/write` operation itself (confirmed present as its own distinct
// string via `az provider operation show --namespace Microsoft.App`), which is exactly what
// AzureContainerAppsDistributor's ContainerAppResource.UpdateAsync (a PATCH of
// configuration.ingress.customDomains) needs. No other Microsoft.App-scoped built-in role covers
// it either (no built-in role anywhere has a literal `Microsoft.App/containerApps/write` or a
// blanket `Microsoft.App/*`/`Microsoft.App/containerApps/*` — checked across every built-in role's
// full action list, not just the Container Apps-named ones). This is despite "Container Apps
// Contributor"'s own description reading "Full management of Container Apps, including creation,
// deletion, and updates" — a known gap between that role's name/description and its actual action
// list. Falling back to Contributor, scoped to just this ONE resource (not the resource group), is
// the narrowest thing that is actually guaranteed to work; re-run the two `az` commands above
// before assuming a narrower built-in has since closed the gap.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles#contributor
var contributorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'b24988ac-6180-42a0-ab88-20f7382dd24c')

// API version matches what Azure.ResourceManager.AppContainers (referenced by
// AzureContainerAppsDistributor) actually calls.
resource containerApp 'Microsoft.App/containerApps@2025-07-01' existing = {
  name: last(split(containerAppResourceId, '/'))
}

resource containerAppRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: containerApp
  name: guid(containerApp.id, principalId, contributorRoleDefinitionId)
  properties: {
    roleDefinitionId: contributorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
