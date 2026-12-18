targetScope = 'resourceGroup'

@description('Azure region for the alert rule resources. Action groups and metric alerts are \'global\' regardless; only the log-based (scheduled query) alerts use this.')
param location string

@description('Full ARM resource ID of the Application Insights component every alert below queries. The rules scope to the component, not to its Log Analytics workspace: the classic table names (traces/exceptions/requests, which modules/workspace_saved_queries.bicep uses too) only resolve with the component as scope. With the workspace as scope, rule creation fails with "Failed to resolve table expression named \'traces\'".')
param appInsightsResourceId string

@description('Full ARM resource ID of an EXISTING action group to notify. Takes priority over alertEmails when both are non-empty. Leave empty together with alertEmails to deploy alerts with no receiver (see enterprise.settings.json\'s _monitoring_comment — the Phase 19 webhook/service-desk/e-mail channels may already cover you).')
param actionGroupResourceId string = ''

@description('E-mail addresses for a new action group this module creates, used only when actionGroupResourceId is empty.')
param alertEmails string[] = []

var hasExistingActionGroup = !empty(actionGroupResourceId)
var createsActionGroup = !hasExistingActionGroup && length(alertEmails) > 0
var effectiveActionGroupResourceId = hasExistingActionGroup
  ? actionGroupResourceId
  : (createsActionGroup ? newActionGroup.id : '')
var hasActionGroup = !empty(effectiveActionGroupResourceId)

resource newActionGroup 'Microsoft.Insights/actionGroups@2023-01-01' = if (createsActionGroup) {
  name: 'ag-autocert'
  location: 'global'
  properties: {
    groupShortName: 'acr-alerts'
    enabled: true
    emailReceivers: [
      for (email, i) in alertEmails: {
        name: 'email-${i}'
        emailAddress: email
        useCommonAlertSchema: true
      }
    ]
  }
}

// Same classic table names (traces/exceptions, not AppTraces/AppExceptions) that
// modules/workspace_saved_queries.bicep already standardized on, which is why every rule scopes to
// appInsightsResourceId (see that parameter). The renewal-failure query deliberately covers BOTH the renewal scheduler's own message
// ("Automatic certificate renewal failed", CertificateRenewalSchedulerOrchestrator.cs) and the
// issuance sub-orchestrator's ("Certificate issuance failed", CertificateIssuanceOrchestrator.cs)
// — the scheduler wraps and retries issuance failures, so either message alone would miss cases
// the other catches first.
resource renewalFailureAlert 'Microsoft.Insights/scheduledQueryRules@2023-03-15-preview' = {
  name: 'alert-autocert-renewal-failure'
  location: location
  properties: {
    displayName: 'AutoCert - certificate renewal failed'
    description: 'A certificate renewal or issuance attempt failed. The scheduler retries automatically (see CertificateRenewalSchedulerOrchestrator.cs), but repeated failures risk an eventual expiry.'
    severity: 1
    enabled: true
    evaluationFrequency: 'PT15M'
    windowSize: 'PT15M'
    scopes: [
      appInsightsResourceId
    ]
    criteria: {
      allOf: [
        {
          query: '''
            union traces, exceptions
            | where message has_any ("Automatic certificate renewal failed", "Certificate issuance failed")
              or outerMessage has_any ("Automatic certificate renewal failed", "Certificate issuance failed")
          '''
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    actions: {
      actionGroups: hasActionGroup ? [
        effectiveActionGroupResourceId
      ] : []
    }
    autoMitigate: true
  }
}

// Narrowed to the two failure-specific messages DistributionActivities.cs logs (Warning/Error),
// not the Info-level start/succeeded/skipped ones modules/workspace_saved_queries.bicep's
// 'distribution-activity' query also matches — this alert only needs to fire on actual failures.
resource distributionFailureAlert 'Microsoft.Insights/scheduledQueryRules@2023-03-15-preview' = {
  name: 'alert-autocert-distribution-failure'
  location: location
  properties: {
    displayName: 'AutoCert - certificate distribution failed'
    description: 'A distribution target failed to receive a renewed certificate. The certificate itself renewed successfully — this only affects pushing it to that target.'
    severity: 2
    enabled: true
    evaluationFrequency: 'PT15M'
    windowSize: 'PT15M'
    scopes: [
      appInsightsResourceId
    ]
    criteria: {
      allOf: [
        {
          query: '''
            traces
            | where message has_any ("Distribution failed", "Distributor threw")
          '''
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    actions: {
      actionGroups: hasActionGroup ? [
        effectiveActionGroupResourceId
      ] : []
    }
    autoMitigate: true
  }
}

// Fed by KeyVaultSecretNewVersionQueueHandler.cs's warning log line, which only exists because
// modules/eventgrid_queue_bridge.bicep subscribes to Microsoft.KeyVault.CertificateNearExpiry —
// see that module's filter comment. This is a best-effort safety net on Key Vault's own
// (non-configurable) near-expiry threshold, not a precise mirror of
// AutoCert__RenewBeforeExpiry's percentage-of-lifetime logic — treat it as a last-resort
// backstop for a certificate whose normal renewal has, for whatever reason, not kept up.
resource certificateNearExpiryAlert 'Microsoft.Insights/scheduledQueryRules@2023-03-15-preview' = {
  name: 'alert-autocert-certificate-near-expiry'
  location: location
  properties: {
    displayName: 'AutoCert - certificate nearing expiry'
    description: 'Key Vault reports a certificate is nearing its own expiry threshold. Not the same signal as AutoCert__RenewBeforeExpiry — see KeyVaultSecretNewVersionQueueHandler.cs\'s LogCertificateNearExpiry comment.'
    severity: 1
    enabled: true
    evaluationFrequency: 'PT15M'
    windowSize: 'PT1H'
    scopes: [
      appInsightsResourceId
    ]
    criteria: {
      allOf: [
        {
          query: '''
            traces
            | where message has "Certificate is nearing expiry per Key Vault's own CertificateNearExpiry event"
          '''
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    actions: {
      actionGroups: hasActionGroup ? [
        effectiveActionGroupResourceId
      ] : []
    }
    autoMitigate: true
  }
}

// HTTP 5xx responses, from Application Insights' request telemetry. Not a platform metric alert:
// Flex Consumption apps do not publish the Http5xx metric that App Service plans do (their metrics
// are execution counts, memory, CPU and instance count), so a metric alert on it fails with
// "Couldn't find a metric named Http5xx". Named -log so it never collides with the old metric alert.
resource http5xxAlert 'Microsoft.Insights/scheduledQueryRules@2023-03-15-preview' = {
  name: 'alert-autocert-http-5xx-log'
  location: location
  properties: {
    displayName: 'AutoCert - HTTP 5xx responses'
    description: 'The web UI or API returned server errors (HTTP 5xx).'
    severity: 2
    enabled: true
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
    scopes: [
      appInsightsResourceId
    ]
    criteria: {
      allOf: [
        {
          query: '''
            requests
            | where toint(resultCode) >= 500
          '''
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    actions: {
      actionGroups: hasActionGroup ? [
        effectiveActionGroupResourceId
      ] : []
    }
    autoMitigate: true
  }
}

output actionGroupResourceId string = effectiveActionGroupResourceId
output hasActionGroup bool = hasActionGroup
