targetScope = 'resourceGroup'

@description('Azure region for the Data Collection Endpoint/Rule and the Workbook. Same region as the rest of this deployment.')
param location string

@description('Name of the existing Log Analytics workspace (see modules/workspace_saved_queries.bicep, which this module is deployed alongside) that hosts the custom compliance table.')
param workspaceName string

@description('Tags to apply to the Data Collection Endpoint/Rule and Workbook resources.')
param tags object = {}

// Phase 32 (Compliance and reporting): a single custom Log Analytics table that every "what did
// the bot do, and when" signal feeds into — certificate renewal evaluations (CertificateActivities.
// EvaluateCertificateRenewal), distribution attempts (DistributionActivities.DistributeToTarget/
// CheckDistributionStatus), and Entra credential rotation evaluations (EntraCredentialActivities.
// PersistRotationOutcome). One flexible schema rather than one table per event type — EventType
// discriminates rows, and most columns are nullable because not every event type populates them
// (e.g. DurationMs only applies to DistributionAttempt rows). See
// src/AutoCert.App/Models/ComplianceEvent.cs for the C# shape that must stay in sync with
// this schema, and src/AutoCert.App/Services/ComplianceReportingService.cs for the
// publisher.
//
// Ingestion goes through the modern Logs Ingestion API (Data Collection Endpoint + Data
// Collection Rule) rather than the legacy HTTP Data Collector API, which Microsoft has deprecated.
// The DCR's stream declaration is the wire schema the app's LogsIngestionClient posts against; the
// dataFlow's transformKql: 'source' (identity transform) maps it straight onto the table below
// unchanged since the column names/types already match — no KQL projection needed.
var complianceTableName = 'AutoCertCompliance_CL'
var complianceStreamName = 'Custom-AutoCertCompliance'

var complianceColumns = [
  { name: 'TimeGenerated', type: 'datetime' }
  { name: 'EventType', type: 'string' }
  { name: 'ResourceType', type: 'string' }
  { name: 'ResourceName', type: 'string' }
  { name: 'TargetId', type: 'string' }
  { name: 'TargetType', type: 'string' }
  { name: 'Outcome', type: 'string' }
  { name: 'ExpiresOnUtc', type: 'datetime' }
  { name: 'WithinSlaWindow', type: 'boolean' }
  { name: 'DurationMs', type: 'real' }
  { name: 'ErrorMessage', type: 'string' }
  { name: 'CorrelationId', type: 'string' }
]

resource workspace 'Microsoft.OperationalInsights/workspaces@2025-07-01' existing = {
  name: workspaceName
}

// Retention deliberately left unset (inherits the workspace's own default, e.g. the 31-day free
// tier on PerGB2018) rather than pinned to something longer — a longer retentionInDays/
// totalRetentionInDays on this table bills separately from the rest of the workspace. Operators
// who want longer SLA-trend history can raise it after the fact (`az monitor log-analytics
// workspace table update --retention-time <days>`) once they've seen actual ingestion volume.
resource complianceTable 'Microsoft.OperationalInsights/workspaces/tables@2023-09-01' = {
  parent: workspace
  name: complianceTableName
  properties: {
    schema: {
      name: complianceTableName
      columns: complianceColumns
    }
  }
}

resource dataCollectionEndpoint 'Microsoft.Insights/dataCollectionEndpoints@2023-03-11' = {
  name: 'dce-autocert'
  location: location
  tags: tags
  properties: {
    networkAcls: {
      publicNetworkAccess: 'Enabled'
    }
  }
}

resource dataCollectionRule 'Microsoft.Insights/dataCollectionRules@2023-03-11' = {
  name: 'dcr-autocert-compliance'
  location: location
  tags: tags
  dependsOn: [
    complianceTable
  ]
  properties: {
    dataCollectionEndpointId: dataCollectionEndpoint.id
    streamDeclarations: {
      '${complianceStreamName}': {
        columns: complianceColumns
      }
    }
    destinations: {
      logAnalytics: [
        {
          workspaceResourceId: workspace.id
          name: 'complianceWorkspace'
        }
      ]
    }
    dataFlows: [
      {
        streams: [
          complianceStreamName
        ]
        destinations: [
          'complianceWorkspace'
        ]
        outputStream: 'Custom-${complianceTableName}'
        transformKql: 'source'
      }
    ]
  }
}

// The RBAC grant onto this DCR deliberately lives in its own module (modules/
// compliance_reporting_rbac.bicep) rather than here. This module's outputs (the DCE endpoint URI,
// DCR immutable id) feed the Function App's own app settings in azuredeploy.bicep — if this module
// also took the Function App's principalId as a param to assign a role here, Bicep's static
// dependency analysis would make the Function App resource depend on this module (via the app
// settings) AND this module depend on the Function App resource (via principalId, for
// SystemAssigned identity that resolves to functionApp.identity.principalId) — a genuine circular
// dependency ARM rejects at deployment. Same reasoning modules/storage_identity_rbac.bicep already
// documents for the same trap. Splitting the RBAC grant into its own module (which depends on both
// this one and the Function App, but which nothing else depends on) keeps the graph acyclic.

// Inventory + SLA + lagging-targets Workbook (Phase 32's other two tasks), reading directly from
// the custom table above. Kept as a plain string literal (not loadJsonContent from a checked-in
// .workbook file) so the KQL and the table schema stay next to each other in one file — see the
// comment on complianceTableName above for why they must move together.
var workbookSerializedData = string({
  version: 'Notebook/1.0'
  items: [
    {
      type: 1
      content: {
        json: '## AutoCert — Compliance and reporting\n\nCertificate/secret inventory, renewal SLA compliance, and distribution targets that are lagging — sourced from the `${complianceTableName}` custom table (see modules/compliance_reporting.bicep). Rows are appended by CertificateActivities.EvaluateCertificateRenewal, DistributionActivities, and EntraCredentialActivities — nothing here is a live Key Vault/Graph read, so a target this bot has never evaluated will not appear.'
      }
      name: 'intro'
    }
    {
      type: 9
      content: {
        version: 'KqlParameterItem/1.0'
        parameters: [
          {
            id: '2f1a6b0e-1c1a-4e9a-9b9a-7a2f6a2b1c10'
            version: 'KqlParameterItem/1.0'
            name: 'TimeRange'
            type: 4
            value: {
              durationMs: 2592000000
            }
            typeSettings: {
              selectableValues: [
                { durationMs: 604800000 }
                { durationMs: 2592000000 }
                { durationMs: 7776000000 }
              ]
            }
          }
        ]
        style: 'pills'
        queryType: 0
        resourceType: 'microsoft.operationalinsights/workspaces'
      }
      name: 'parameters'
    }
    {
      type: 3
      content: {
        version: 'KqlItem/1.0'
        query: '${complianceTableName}\n| where TimeGenerated {TimeRange}\n| where EventType in ("CertificateEvaluated", "SecretRotationEvaluated")\n| summarize arg_max(TimeGenerated, *) by EventType, ResourceType, ResourceName\n| project ResourceType, ResourceName, LastCheckedUtc = TimeGenerated, Outcome, ExpiresOnUtc, DaysUntilExpiry = datetime_diff(\'day\', ExpiresOnUtc, now()), ErrorMessage\n| order by DaysUntilExpiry asc'
        size: 0
        title: 'Certificate / secret inventory — latest known status per resource'
        queryType: 0
        resourceType: 'microsoft.operationalinsights/workspaces'
      }
      name: 'inventory'
    }
    {
      type: 3
      content: {
        version: 'KqlItem/1.0'
        query: '${complianceTableName}\n| where TimeGenerated {TimeRange}\n| where EventType == "CertificateEvaluated" and Outcome == "Renewing"\n| summarize Renewals = count(), WithinSla = countif(WithinSlaWindow == true) by bin(TimeGenerated, 1d)\n| extend SlaPercent = round(100.0 * WithinSla / Renewals, 1)\n| project TimeGenerated, Renewals, WithinSla, SlaPercent\n| order by TimeGenerated asc'
        size: 0
        title: 'Renewal SLA compliance — daily % of renewals triggered before expiry'
        queryType: 0
        resourceType: 'microsoft.operationalinsights/workspaces'
        visualization: 'linechart'
      }
      name: 'sla'
    }
    {
      type: 3
      content: {
        version: 'KqlItem/1.0'
        query: '${complianceTableName}\n| where TimeGenerated {TimeRange}\n| where EventType == "DistributionAttempt"\n| summarize Attempts = count(), Failures = countif(Outcome == "Failed"), AvgDurationMs = avg(DurationMs), LastFailureUtc = maxif(TimeGenerated, Outcome == "Failed") by TargetId, TargetType, ResourceName\n| extend FailureRate = round(100.0 * Failures / Attempts, 1)\n| where Failures > 0\n| project TargetId, TargetType, CertificateName = ResourceName, Attempts, Failures, FailureRate, AvgDurationMs = round(AvgDurationMs, 0), LastFailureUtc\n| order by FailureRate desc, Failures desc'
        size: 0
        title: 'Lagging distribution targets — repeated failures in the selected window'
        queryType: 0
        resourceType: 'microsoft.operationalinsights/workspaces'
      }
      name: 'lagging-targets'
    }
  ]
  '$schema': 'https://github.com/Microsoft/Application-Insights-Workbooks/blob/master/schema/workbook.json'
})

resource complianceWorkbook 'Microsoft.Insights/workbooks@2023-06-01' = {
  name: guid('autocert-compliance-workbook', workspace.id)
  location: location
  tags: tags
  kind: 'shared'
  properties: {
    displayName: 'AutoCert - Compliance and reporting'
    serializedData: workbookSerializedData
    category: 'workbook'
    sourceId: workspace.id
  }
}

output dataCollectionEndpointUri string = dataCollectionEndpoint.properties.logsIngestion.endpoint
output dataCollectionRuleImmutableId string = dataCollectionRule.properties.immutableId
output dataCollectionRuleResourceId string = dataCollectionRule.id
output streamName string = complianceStreamName
output tableName string = complianceTableName
