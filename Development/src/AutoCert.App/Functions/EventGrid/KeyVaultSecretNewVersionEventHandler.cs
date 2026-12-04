using System.Text.Json;

using AutoCert.App.Functions.Orchestration;

using Azure.Messaging.EventGrid;

using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.EventGrid;

/// <summary>
/// Event Grid handler that starts the <see cref="CertificateDistributionOrchestrator"/>
/// whenever a new secret or certificate version is created in the Bot Key Vault.
///
/// This complements the issuance-orchestrator hook: it covers renewals originated
/// outside the bot (manual imports, other tooling) so distribution stays in sync
/// with Key Vault regardless of who wrote the new version.
///
/// De-duplication: a deterministic orchestration instance id
/// (<c>dist-eg-{certificateName}-{version}</c>) is used so paired events
/// (<c>SecretNewVersionCreated</c> + <c>CertificateNewVersionCreated</c>) collapse to
/// a single distribution run. Distributors themselves are idempotent, so any overlap
/// with the timer-hook distribution simply reports <c>Skipped</c>.
///
/// This is the webhook-delivered sibling of <see cref="KeyVaultSecretNewVersionQueueHandler"/>,
/// which covers the same two event types via a Storage Queue destination for Enterprise mode
/// (publicNetworkAccess: 'Disabled' makes this handler's webhook endpoint unreachable there). Both
/// share <see cref="ProcessEventAsync"/> so there is exactly one copy of the scheduling logic.
/// </summary>
public partial class KeyVaultSecretNewVersionEventHandler(ILogger<KeyVaultSecretNewVersionEventHandler> logger)
{
    private const string SecretNewVersionEventType = "Microsoft.KeyVault.SecretNewVersionCreated";
    private const string CertificateNewVersionEventType = "Microsoft.KeyVault.CertificateNewVersionCreated";

    [Function(nameof(KeyVaultSecretNewVersionEventHandler))]
    public async Task Run(
        [EventGridTrigger] EventGridEvent eventGridEvent,
        [DurableClient] DurableTaskClient starter)
    {
        ArgumentNullException.ThrowIfNull(eventGridEvent);
        ArgumentNullException.ThrowIfNull(starter);

        await ProcessEventAsync(eventGridEvent, starter, logger);
    }

    /// <summary>
    /// Schedules (or de-dups) the distribution orchestration for a single Key Vault new-version
    /// event. Shared by both delivery paths — see the type summary above.
    /// </summary>
    internal static async Task ProcessEventAsync(EventGridEvent eventGridEvent, DurableTaskClient starter, ILogger logger)
    {
        if (!IsSupportedEventType(eventGridEvent.EventType))
        {
            LogIgnoredEventType(logger, eventGridEvent.EventType);
            return;
        }

        KeyVaultNewVersionEventData? data;
        try
        {
            data = eventGridEvent.Data.ToObjectFromJson<KeyVaultNewVersionEventData>();
        }
        catch (JsonException ex)
        {
            LogInvalidEventData(logger, ex, eventGridEvent.EventType);
            return;
        }

        if (data is null || string.IsNullOrWhiteSpace(data.ObjectName))
        {
            LogEventMissingObjectName(logger, eventGridEvent.EventType);
            return;
        }

        var certificateName = data.ObjectName;
        var version = string.IsNullOrWhiteSpace(data.Version) ? "unknown" : data.Version;
        var instanceId = ComputeInstanceId(certificateName, version);

        LogEventReceived(logger, eventGridEvent.EventType, certificateName, version, data.VaultName ?? string.Empty);

        try
        {
            var scheduledInstanceId = await starter.ScheduleNewOrchestrationInstanceAsync(
                nameof(CertificateDistributionOrchestrator.DistributeCertificate),
                new DistributeCertificateInput(certificateName),
                new StartOrchestrationOptions
                {
                    InstanceId = instanceId
                });

            LogDistributionScheduled(logger, certificateName, scheduledInstanceId);
        }
        catch (InvalidOperationException ex)
        {
            // Durable rejects duplicate instance ids — that's the desired de-dup behavior.
            LogDistributionAlreadyScheduled(logger, ex, certificateName, instanceId);
        }
    }

    /// <summary>Returns <c>true</c> for the Key Vault event types this handler cares about.</summary>
    public static bool IsSupportedEventType(string? eventType) =>
        eventType is SecretNewVersionEventType or CertificateNewVersionEventType;

    /// <summary>
    /// Computes the deterministic Durable orchestration instance id used to de-dup
    /// concurrent secret/certificate events for the same certificate version.
    /// </summary>
    public static string ComputeInstanceId(string certificateName, string version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(certificateName);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        return $"dist-eg-{Sanitize(certificateName)}-{Sanitize(version)}";
    }

    private static string Sanitize(string value) =>
        new(value.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());

    [LoggerMessage(LogLevel.Debug, "Ignored Event Grid event of unsupported type. EventType: {EventType}")]
    private static partial void LogIgnoredEventType(ILogger logger, string eventType);

    [LoggerMessage(LogLevel.Warning, "Event Grid event data failed to deserialize. EventType: {EventType}")]
    private static partial void LogInvalidEventData(ILogger logger, Exception exception, string eventType);

    [LoggerMessage(LogLevel.Warning, "Event Grid event is missing the ObjectName property. EventType: {EventType}")]
    private static partial void LogEventMissingObjectName(ILogger logger, string eventType);

    [LoggerMessage(LogLevel.Information, "Key Vault event received. EventType: {EventType}. CertificateName: {CertificateName}. Version: {Version}. VaultName: {VaultName}")]
    private static partial void LogEventReceived(ILogger logger, string eventType, string certificateName, string version, string vaultName);

    [LoggerMessage(LogLevel.Information, "Distribution orchestration scheduled from Event Grid. CertificateName: {CertificateName}. InstanceId: {InstanceId}")]
    private static partial void LogDistributionScheduled(ILogger logger, string certificateName, string instanceId);

    [LoggerMessage(LogLevel.Information, "Distribution orchestration already exists — event is a duplicate. CertificateName: {CertificateName}. InstanceId: {InstanceId}")]
    private static partial void LogDistributionAlreadyScheduled(ILogger logger, Exception exception, string certificateName, string instanceId);
}
