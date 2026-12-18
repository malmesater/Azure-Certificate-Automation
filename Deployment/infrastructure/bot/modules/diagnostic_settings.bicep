targetScope = 'resourceGroup'

@description('Which target resource type this invocation attaches diagnostics to. Diagnostic settings are ARM "extension resources" that must scope to a resource of a statically-known type — Bicep has no supported way to scope one generically off an arbitrary resource ID (confirmed: resource-typed parameters that could do that require an experimental, non-stable feature flag) — so this module fans out into one typed branch per case instead of a single generic one. All six calls in azuredeploy.bicep still go through this one file, which is what keeps the \'one module\' shape the rest of this deployment\'s modules follow.')
@allowed([
  'site'
  'serverfarm'
  'vault'
  'blobServices'
  'queueServices'
  'tableServices'
])
param resourceType string

@description('Full ARM resource ID of the target resource diagnostics are enabled on.')
param targetResourceId string

@description('Full ARM resource ID of the platform-owned Log Analytics workspace every log and metric is sent to.')
param workspaceResourceId string

@description('Name of the diagnostic setting resource itself. Only needs to be unique per target resource, not across targets, since every call here targets a different resource.')
param name string = 'diag-platform-workspace'

// categoryGroup 'allLogs' covers every log category the target resource type currently exposes,
// including ones added after this file was written — no per-category enumeration to keep in sync.
// Key Vault's AuditEvent category (the one that matters most for audit, per the Enterprise design
// doc) is included here, not singled out, since 'allLogs' already carries it.
var diagnosticSettingProperties = {
  workspaceId: workspaceResourceId
  logs: [
    {
      categoryGroup: 'allLogs'
      enabled: true
    }
  ]
  metrics: [
    {
      category: 'AllMetrics'
      enabled: true
    }
  ]
}

// enterprise.settings.json's monitoring.diagnosticsRetentionDays is deliberately NOT wired into a
// retentionPolicy below: Microsoft.Insights/diagnosticSettings' retentionPolicy field only takes
// effect when the destination is a Storage account or Event Hub — it is silently ignored when the
// destination is a Log Analytics workspace, which is the only destination this module supports.
// Retention for a workspace destination is the workspace's own setting, owned by the platform team
// per that field's _monitoring_comment — this module has nothing to configure.

resource site 'Microsoft.Web/sites@2025-03-01' existing = if (resourceType == 'site') {
  name: last(split(targetResourceId, '/'))
}

resource siteDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = if (resourceType == 'site') {
  name: name
  scope: site
  properties: diagnosticSettingProperties
}

resource serverfarm 'Microsoft.Web/serverfarms@2025-03-01' existing = if (resourceType == 'serverfarm') {
  name: last(split(targetResourceId, '/'))
}

// An App Service plan exposes no log categories at all (only AllMetrics), so asking for the
// 'allLogs' group fails with "CategoryGroup: 'allLogs' is not supported". Metrics only here.
resource serverfarmDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = if (resourceType == 'serverfarm') {
  name: name
  scope: serverfarm
  properties: {
    workspaceId: workspaceResourceId
    metrics: diagnosticSettingProperties.metrics
  }
}

resource vault 'Microsoft.KeyVault/vaults@2025-05-01' existing = if (resourceType == 'vault') {
  name: last(split(targetResourceId, '/'))
}

resource vaultDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = if (resourceType == 'vault') {
  name: name
  scope: vault
  properties: diagnosticSettingProperties
}

// Storage sub-services are nested resources; existing declarations use the compound
// '<account>/<service>' name form rather than a parent: reference, since this module only has the
// target's resource ID string, not a symbol for the parent storage account.
var storageAccountName = split(targetResourceId, '/')[8]
var storageServiceName = last(split(targetResourceId, '/'))

resource blobServices 'Microsoft.Storage/storageAccounts/blobServices@2025-06-01' existing = if (resourceType == 'blobServices') {
  name: '${storageAccountName}/${storageServiceName}'
}

resource blobServicesDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = if (resourceType == 'blobServices') {
  name: name
  scope: blobServices
  properties: diagnosticSettingProperties
}

resource queueServices 'Microsoft.Storage/storageAccounts/queueServices@2025-06-01' existing = if (resourceType == 'queueServices') {
  name: '${storageAccountName}/${storageServiceName}'
}

resource queueServicesDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = if (resourceType == 'queueServices') {
  name: name
  scope: queueServices
  properties: diagnosticSettingProperties
}

resource tableServices 'Microsoft.Storage/storageAccounts/tableServices@2025-06-01' existing = if (resourceType == 'tableServices') {
  name: '${storageAccountName}/${storageServiceName}'
}

resource tableServicesDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = if (resourceType == 'tableServices') {
  name: name
  scope: tableServices
  properties: diagnosticSettingProperties
}
