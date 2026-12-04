using System.Text.Json;

using Azure.Messaging.EventGrid;

using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.EventGrid;

/// <summary>
/// Storage-Queue-delivered sibling of <see cref="KeyVaultSecretNewVersionEventHandler"/>, for
/// Enterprise deployments (Phase 20 step 20.5). Enterprise mode sets the Function App's
/// publicNetworkAccess to 'Disabled', so Event Grid's webhook destination — the mechanism the
/// sibling handler above relies on — can never be reached. modules/eventgrid_queue_bridge.bicep
/// points the same two Key Vault event types at a Storage Queue on the bot's own storage account
/// instead, which this handler drains over that account's private endpoint. Both handlers share
/// <see cref="KeyVaultSecretNewVersionEventHandler.ProcessEventAsync"/>, so there is exactly one
/// copy of the de-dup/scheduling logic.
///
/// Also observes <c>Microsoft.KeyVault.CertificateNearExpiry</c> (Phase 20 step 20.6) — added to
/// this bridge's filter only, not the standard webhook one, since it exists purely to feed
/// modules/alerts.bicep's near-expiry alert, which only exists in Enterprise mode. That event is
/// logged as a warning, never handed to <c>ProcessEventAsync</c> (it isn't a "distribute this
/// certificate" event) — see <see cref="LogCertificateNearExpiry"/>.
/// </summary>
public partial class KeyVaultSecretNewVersionQueueHandler(ILogger<KeyVaultSecretNewVersionQueueHandler> logger)
{
    /// <summary>
    /// Must match modules/eventgrid_queue_bridge.bicep's <c>queueName</c> parameter value, set
    /// from azuredeploy.bicep's <c>eventGridQueueName</c> variable — Bicep cannot reference a C#
    /// constant, so the two are kept in sync by hand.
    /// </summary>
    internal const string QueueName = "kv-secret-new-version-events";

    private const string CertificateNearExpiryEventType = "Microsoft.KeyVault.CertificateNearExpiry";

    [Function(nameof(KeyVaultSecretNewVersionQueueHandler))]
    public async Task Run(
        [QueueTrigger(QueueName)] string queueMessage,
        [DurableClient] DurableTaskClient starter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueMessage);
        ArgumentNullException.ThrowIfNull(starter);

        EventGridEvent[] events;
        try
        {
            events = ParseQueueMessage(queueMessage);
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            LogQueueMessageUnparseable(logger, ex, queueMessage.Length);
            return;
        }

        foreach (var eventGridEvent in events)
        {
            if (eventGridEvent.EventType == CertificateNearExpiryEventType)
            {
                LogCertificateNearExpiry(eventGridEvent, logger);
                continue;
            }

            await KeyVaultSecretNewVersionEventHandler.ProcessEventAsync(eventGridEvent, starter, logger);
        }
    }

    /// <summary>
    /// Logs Key Vault's own <c>CertificateNearExpiry</c> signal as a warning so
    /// modules/alerts.bicep's log-based alert rule can fire on it. This is a best-effort safety
    /// net, not a precise mirror of <c>AutoCertOptions.RenewBeforeExpiry</c>'s
    /// percentage-of-lifetime logic — Key Vault decides the threshold internally and it isn't
    /// configurable from this app.
    /// </summary>
    private static void LogCertificateNearExpiry(EventGridEvent eventGridEvent, ILogger logger)
    {
        KeyVaultNewVersionEventData? data;
        try
        {
            data = eventGridEvent.Data.ToObjectFromJson<KeyVaultNewVersionEventData>();
        }
        catch (JsonException)
        {
            data = null;
        }

        LogCertificateNearExpiryWarning(logger, data?.ObjectName ?? "(unknown)", data?.VaultName ?? "(unknown)");
    }

    /// <summary>
    /// Parses an Event Grid Storage Queue delivery into one or more <see cref="EventGridEvent"/>
    /// instances. <see cref="EventGridEvent.ParseMany(BinaryData)"/> accepts either a single event
    /// object or a JSON array, covering both shapes Event Grid's documentation describes for this
    /// destination type. NOT independently confirmed against a live delivery whether the message
    /// text arrives as plain JSON or base64-encoded (Event Grid writes directly via the Queue REST
    /// API, which does not require base64 the way the client SDKs' default encoding does) — the
    /// base64 fallback below exists purely as a safety net for that unconfirmed case.
    /// </summary>
    internal static EventGridEvent[] ParseQueueMessage(string queueMessage)
    {
        try
        {
            return EventGridEvent.ParseMany(BinaryData.FromString(queueMessage));
        }
        catch (JsonException)
        {
            var decoded = Convert.FromBase64String(queueMessage);
            return EventGridEvent.ParseMany(BinaryData.FromBytes(decoded));
        }
    }

    [LoggerMessage(LogLevel.Warning, "Event Grid queue message failed to parse as JSON or base64-encoded JSON. MessageLength: {MessageLength}")]
    private static partial void LogQueueMessageUnparseable(ILogger logger, Exception exception, int messageLength);

    [LoggerMessage(LogLevel.Warning, "Certificate is nearing expiry per Key Vault's own CertificateNearExpiry event. CertificateName: {CertificateName}. VaultName: {VaultName}")]
    private static partial void LogCertificateNearExpiryWarning(ILogger logger, string certificateName, string vaultName);
}
