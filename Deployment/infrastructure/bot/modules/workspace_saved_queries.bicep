targetScope = 'resourceGroup'

@description('Name of the existing Log Analytics workspace (workspace-based Application Insights) to attach the saved KQL troubleshooting queries to.')
param workspaceName string

// Curated KQL saved searches for troubleshooting AutoCert without having to hand-write
// queries from scratch every time. All grouped under the "AutoCert" category so they
// show up together under Logs > Queries in the portal. Query text mirrors the ILogger call
// sites in src/AutoCert.App — keep the `has`/`contains` filters in sync with the actual
// LoggerMessage templates if those message strings change.
//
// Deliberately uses the classic Application Insights table names (exceptions/traces/requests/
// dependencies, lower-case) rather than the workspace-native AppExceptions/AppTraces/etc. —
// the classic names resolve from *both* the Application Insights resource's own Logs blade and
// the underlying Log Analytics workspace's Logs blade, whereas AppExceptions/AppTraces only
// resolve when the workspace itself is the query scope. Since these saved searches are opened
// most often via the Application Insights resource (the more discoverable entry point), the
// classic names are the compatible choice.
var queries = [
  {
    id: 'recent-exceptions'
    displayName: 'AutoCert - Recent exceptions (last 24h)'
    query: '''
exceptions
| where timestamp > ago(24h)
| order by timestamp desc
| project timestamp, operation_Name, type, outerMessage, innermostMessage, details, customDimensions
| take 100
'''
  }
  {
    id: 'certificate-issuance-failed'
    displayName: 'AutoCert - Certificate issuance/renewal failures'
    query: '''
union traces, exceptions
| where timestamp > ago(7d)
| where message has "Certificate issuance failed" or outerMessage has "Certificate issuance failed"
| order by timestamp desc
| project timestamp, itemType, message, outerMessage, type, details, operation_Id, customDimensions
'''
  }
  {
    id: 'distribution-activity'
    displayName: 'AutoCert - Distribution activity (started/succeeded/skipped/failed/threw)'
    query: '''
traces
| where timestamp > ago(7d)
| where message has_any ("Distribution started", "Distribution succeeded", "Distribution skipped", "Distribution failed", "Distributor threw", "Distribution fan-out", "Distribution fan-in")
| order by timestamp desc
| project timestamp, severityLevel, message, operation_Id, customDimensions
'''
  }
  {
    id: 'failed-http-requests'
    displayName: 'AutoCert - Failed HTTP requests (non-2xx)'
    query: '''
requests
| where timestamp > ago(24h)
| where success == false
| order by timestamp desc
| project timestamp, name, url, resultCode, duration, operation_Id
| take 100
'''
  }
  {
    id: 'orchestration-timeline-by-operation'
    displayName: 'AutoCert - Full trace timeline for one OperationId'
    query: '''
// Replace the operation_Id below with the one from another query's results (e.g. from
// "Certificate issuance/renewal failures") to see every log line for that single
// orchestration run, in order.
union traces, exceptions, requests, dependencies
| where timestamp > ago(7d)
| where operation_Id == "REPLACE_WITH_OPERATION_ID"
| order by timestamp asc
| project timestamp, itemType, message, outerMessage, name, resultCode, success
'''
  }
  {
    id: 'appservice-distributor-errors'
    displayName: 'AutoCert - Azure App Service distributor errors'
    query: '''
traces
| where timestamp > ago(7d)
| where message has_any ("No hostname bindings", "Certificate import did not converge", "are bound to site")
| order by timestamp desc
| project timestamp, severityLevel, message, operation_Id, customDimensions
'''
  }
]

resource workspace 'Microsoft.OperationalInsights/workspaces@2025-07-01' existing = {
  name: workspaceName
}

resource savedSearches 'Microsoft.OperationalInsights/workspaces/savedSearches@2020-08-01' = [
  for q in queries: {
    parent: workspace
    name: 'autocert-${q.id}'
    properties: {
      category: 'AutoCert'
      displayName: q.displayName
      query: q.query
      version: 2
    }
  }
]
