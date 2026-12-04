namespace AutoCert.App.Models;

/// <summary>
/// One row published to the custom Log Analytics table created by
/// <c>deploy/bot/modules/compliance_reporting.bicep</c> (<c>AutoCertCompliance_CL</c>) —
/// see <see cref="AutoCert.App.Services.ComplianceReportingService"/>. Property names are
/// serialized as-is (no camelCase policy — see that service) and must stay in sync with that
/// module's <c>complianceColumns</c> variable, since the Data Collection Rule's stream declaration
/// is the wire schema the Logs Ingestion API validates against.
/// </summary>
/// <remarks>
/// A single flexible shape covers every <see cref="EventType"/> rather than one type per event —
/// most columns are nullable because a given event type only populates a subset (e.g.
/// <see cref="DurationMs"/> only applies to <c>DistributionAttempt</c> rows).
/// </remarks>
public sealed class ComplianceEvent
{
    /// <summary>UTC timestamp the event describes. Not necessarily "now" — callers pass the moment the underlying evaluation/attempt actually happened.</summary>
    public required DateTimeOffset TimeGenerated { get; init; }

    /// <summary>
    /// One of <c>"CertificateEvaluated"</c> (published by <c>CertificateActivities.EvaluateCertificateRenewal</c>),
    /// <c>"DistributionAttempt"</c> (published by <c>DistributionActivities</c>), or
    /// <c>"SecretRotationEvaluated"</c> (published by <c>EntraCredentialActivities.PersistRotationOutcome</c>).
    /// </summary>
    public required string EventType { get; init; }

    /// <summary>"Certificate" or "Secret" — which registry this row's <see cref="ResourceName"/> lives in.</summary>
    public required string ResourceType { get; init; }

    /// <summary>Key Vault certificate name, or the Entra credential target's display name.</summary>
    public required string ResourceName { get; init; }

    /// <summary>Distribution target id or Entra credential target id. Null for <c>CertificateEvaluated</c> rows, which are not target-specific.</summary>
    public string? TargetId { get; init; }

    /// <summary>Distribution <c>TargetType</c> or Entra <c>CredentialType</c>. Null for <c>CertificateEvaluated</c> rows.</summary>
    public string? TargetType { get; init; }

    /// <summary>Outcome as its enum's own <c>ToString()</c> — e.g. <c>DistributionOutcome</c>'s "Succeeded"/"Failed"/"Skipped", or "Renewing"/"Scheduled"/"Stopped" for a certificate evaluation.</summary>
    public required string Outcome { get; init; }

    /// <summary>Certificate/credential expiry, when known. Null for <c>DistributionAttempt</c> rows.</summary>
    public DateTimeOffset? ExpiresOnUtc { get; init; }

    /// <summary>
    /// For a <c>CertificateEvaluated</c> row where a renewal was actually triggered: whether it
    /// was triggered while the certificate was still valid (<c>ExpiresOnUtc &gt; TimeGenerated</c>)
    /// rather than after it had already expired (an overdue/emergency renewal). Null when no
    /// renewal was triggered by this evaluation, or for event types this doesn't apply to.
    /// </summary>
    public bool? WithinSlaWindow { get; init; }

    /// <summary>Duration of a distribution attempt, in milliseconds. Only set for <c>DistributionAttempt</c> rows.</summary>
    public double? DurationMs { get; init; }

    /// <summary>Error detail when <see cref="Outcome"/> represents a failure.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>Correlation id linking this row back to the orchestration run that produced it, when available.</summary>
    public string? CorrelationId { get; init; }
}
