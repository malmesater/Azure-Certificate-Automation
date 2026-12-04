using AutoCert.App.Models;
using AutoCert.App.Options;

using Azure.Core;
using Azure.Monitor.Ingestion;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCert.App.Services;

/// <summary>
/// Best-effort publisher for <see cref="ComplianceEvent"/> rows (Phase 32: Compliance and
/// reporting) — posts to the Data Collection Rule created by
/// <c>deploy/bot/modules/compliance_reporting.bicep</c> via the Logs Ingestion API. Compliance
/// reporting is purely observational: a publish failure (misconfiguration, transient network
/// error, missing RBAC before a redeploy has propagated) must never affect the certificate
/// renewal, distribution, or credential rotation flow that's actually calling this — every
/// exception is caught and logged, never rethrown, mirroring how <c>DistributionActivities</c>
/// treats its own best-effort registry-status writes.
/// </summary>
public partial class ComplianceReportingService(
    IOptions<AutoCertOptions> options,
    TokenCredential credential,
    ILogger<ComplianceReportingService> logger)
{
    private readonly Lazy<LogsIngestionClient?> _client = new(() => CreateClient(options.Value.ComplianceReporting, credential));

    public async Task PublishAsync(ComplianceEvent complianceEvent, CancellationToken cancellationToken = default)
    {
        var reportingOptions = options.Value.ComplianceReporting;

        if (reportingOptions is null || string.IsNullOrWhiteSpace(reportingOptions.DataCollectionRuleId) || string.IsNullOrWhiteSpace(reportingOptions.StreamName))
        {
            // Not configured (older deployment that hasn't redeployed since Phase 32, or the
            // module simply hasn't finished its own rollout yet) — silently skip rather than log
            // noise on every single renewal/distribution/rotation evaluation.
            return;
        }

        var client = _client.Value;

        if (client is null)
        {
            return;
        }

        try
        {
            await client.UploadAsync(reportingOptions.DataCollectionRuleId, reportingOptions.StreamName, [complianceEvent], cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogPublishFailed(logger, ex, complianceEvent.EventType, complianceEvent.ResourceName);
        }
    }

    private static LogsIngestionClient? CreateClient(ComplianceReportingOptions? reportingOptions, TokenCredential credential)
    {
        if (reportingOptions is null || string.IsNullOrWhiteSpace(reportingOptions.DataCollectionEndpoint))
        {
            return null;
        }

        if (!Uri.TryCreate(reportingOptions.DataCollectionEndpoint, UriKind.Absolute, out var endpoint))
        {
            return null;
        }

        return new LogsIngestionClient(endpoint, credential);
    }

    [LoggerMessage(LogLevel.Warning, "Failed to publish a compliance event and it was dropped. EventType: {EventType}. ResourceName: {ResourceName}")]
    private static partial void LogPublishFailed(ILogger logger, Exception exception, string eventType, string resourceName);
}
