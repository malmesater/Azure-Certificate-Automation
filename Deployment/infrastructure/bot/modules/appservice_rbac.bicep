targetScope = 'resourceGroup'

@description('Full ARM resource ID of the Azure App Service site to grant certificate-push access to. Only its resourceGroup is actually used for scoping — see the note on siteRoleAssignment below.')
param appServiceSiteResourceId string

@description('Object ID of the managed identity that needs to push certificates to this site.')
param principalId string

// Website Contributor: manage the site's hostname SSL bindings and its certificates, scoped to
// this RESOURCE GROUP — not just the site. Unlike the DNS-zone/release-storage precedents this
// mirrors, the certificate resource this distributor creates (Microsoft.Web/certificates) is a
// sibling of the site within the resource group, not a child of it — Azure RBAC only grants
// rights to create a resource at the exact scope (or a broader one) where that resource lives,
// so a role assignment scoped to just the site would not cover creating the certificate. This is
// a materially bigger grant than the DNS-zone/release-storage patterns (covers every
// Microsoft.Web resource in the group, not just this one site) — there is no narrower built-in
// role that covers "manage this one site's bindings + create Microsoft.Web/certificates in its
// resource group" without going that wide.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles#website-contributor
var websiteContributorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'de139f84-1756-47ae-9be6-808fbbe84772')

// Web Plan Contributor: grants Microsoft.Web/serverfarms/write (and no data-plane access to the
// sites running on it). Website Contributor above only grants Microsoft.Web/serverfarms/*read* —
// it does not cover write. AzureAppServiceDistributor sets ServerFarmId on the
// Microsoft.Web/certificates resource it creates (linking the certificate to the site's App
// Service Plan) — same "linked resource" ARM requirement as the Key Vault Deployment/action grant:
// the identity performing that write needs write rights on every resource being linked to, even
// though the plan itself is never actually modified. Without this, certificate creation fails
// with LinkedAuthorizationFailed on the serverfarm scope.
// https://learn.microsoft.com/azure/role-based-access-control/built-in-roles#web-plan-contributor
var webPlanContributorRoleDefinitionId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '2cc479cb-7b4d-49a8-b449-8c00fd0f0a4b')

resource siteRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(resourceGroup().id, appServiceSiteResourceId, principalId, websiteContributorRoleDefinitionId)
  properties: {
    roleDefinitionId: websiteContributorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}

resource serverFarmRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(resourceGroup().id, appServiceSiteResourceId, principalId, webPlanContributorRoleDefinitionId)
  properties: {
    roleDefinitionId: webPlanContributorRoleDefinitionId
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
