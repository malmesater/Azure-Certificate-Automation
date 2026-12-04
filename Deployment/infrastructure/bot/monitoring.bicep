targetScope = 'resourceGroup'

// New-workspace-only Log Analytics stack, split out of azuredeploy.bicep so a newly-created
// workspace can be placed in its own resource group/subscription independently of compute (see
// Deployment/infrastructure/main.bicep's placement.logAnalytics). Deployment/infrastructure/main.bicep only invokes this module when
// monitoring.createNew is true — the "reference an EXISTING workspace" path (settings/
// default.settings.json monitoring.existingWorkspaceResourceId, or Enterprise mode's mandatory
// enterprise.monitoring.logAnalyticsWorkspaceResourceId) stays a pure passthrough in main.bicep,
// exactly as it was in azuredeploy.bicep before this split.
//
// Deliberately just the workspace resource — modules/workspace_saved_queries.bicep stays in
// Deployment/infrastructure/bot/azuredeploy.bicep instead of living here, because it attaches saved KQL queries
// UNCONDITIONALLY (for both a newly-created and a bring-your-own EXISTING workspace), so it has to
// be issued from whichever file already handles both cases uniformly — cross-scoped to the
// workspace's own resource group via
// `scope: resourceGroup(split(logAnalyticsWorkspaceResourceId, '/')[2], split(logAnalyticsWorkspaceResourceId, '/')[4])`,
// unchanged from how the existing-workspace case already worked before this split.

@description('Azure region for the Log Analytics workspace. Always the same region as the rest of this deployment — placement only changes which resource group/subscription this workspace lands in, never the region.')
param location string

@description('Name of the new Log Analytics workspace.')
param workspaceName string

@description('Tags to apply to the workspace (tagsByResource[\'Microsoft.OperationalInsights/workspaces\']).')
param tags object = {}

resource workspace 'Microsoft.OperationalInsights/workspaces@2025-07-01' = {
  name: workspaceName
  location: location
  tags: tags
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
  }
}

output workspaceResourceId string = workspace.id
output workspaceName string = workspace.name
