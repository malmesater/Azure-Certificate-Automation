using AutoCert.App.Options;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCert.App.Notifications;

// Mirrors WebhookInvoker/ServiceDeskInvoker: one Send*EventAsync method per event. Unlike webhook
// targets (each posted to individually, since each has its own endpoint), matching recipient
// groups for a given event are merged into one de-duplicated recipient list and sent as a single
// e-mail through the one shared Provider/SMTP/Graph channel (see EmailOptions — recipients are
// per-group, the channel/credentials are not). Delivery failures are logged and swallowed — a
// broken e-mail channel should never fail the underlying certificate/credential/update operation
// that triggered it.
public partial class EmailInvoker(IEmailSender emailSender, IOptions<EmailOptions> options, ILogger<EmailInvoker> logger)
{
    private readonly EmailOptions _options = options.Value;

    public Task SendCompletedEventAsync(string certificateName, DateTimeOffset? expirationDate, IEnumerable<string> dnsNames, string acmeEndpoint)
    {
        var names = string.Join(", ", dnsNames);
        var expiration = expirationDate is not null ? $" New expiration: {expirationDate:u}." : string.Empty;

        return SendAsync(
            WebhookEvents.Completed,
            $"Certificate issued/renewed: {certificateName}",
            $"Certificate '{certificateName}' ({names}) was issued/renewed/distributed via {acmeEndpoint}.{expiration}");
    }

    public Task SendFailedEventAsync(string certificateName, IEnumerable<string> dnsNames)
    {
        var names = string.Join(", ", dnsNames);

        return SendAsync(
            WebhookEvents.Failed,
            $"Certificate issuance/renewal failed: {certificateName}",
            $"Certificate '{certificateName}' ({names}) failed to issue/renew/distribute. Check the AutoCert function app logs for details.");
    }

    public Task SendUpdateAvailableEventAsync(string currentVersion, string latestVersion) =>
        SendAsync(
            WebhookEvents.UpdateAvailable,
            "AutoCert update available",
            $"A newer AutoCert release ({latestVersion}) is available. Running version: {currentVersion}.");

    public Task SendCredentialRotatedEventAsync(string displayName, string objectId, DateTimeOffset? newExpiresAtUtc)
    {
        var expiration = newExpiresAtUtc is not null ? $" Expires: {newExpiresAtUtc:u}." : string.Empty;

        return SendAsync(
            WebhookEvents.CredentialRotated,
            $"Entra ID credential rotated: {displayName}",
            $"A new credential was added for Entra object '{objectId}' ({displayName}).{expiration}");
    }

    public Task SendCredentialRotationFailedEventAsync(string displayName, string objectId, string error) =>
        SendAsync(
            WebhookEvents.CredentialRotationFailed,
            $"Entra ID credential rotation failed: {displayName}",
            $"Rotating the credential for Entra object '{objectId}' ({displayName}) failed: {error}");

    public Task SendAutomationFailedEventAsync(string certificateName, string targetType, string targetName, string error) =>
        SendAsync(
            WebhookEvents.AutomationFailed,
            $"Automation failed: {certificateName} on {targetName}",
            $"Updating certificate '{certificateName}' on {targetType} '{targetName}' failed: {error}");

    private async Task SendAsync(WebhookEvents triggeredEvent, string subject, string body)
    {
        if (_options.Provider == EmailProvider.None)
        {
            return;
        }

        var recipients = _options.EffectiveRecipientGroups
            .Where(group => (group.Events & triggeredEvent) != 0)
            .SelectMany(group => group.Recipients)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (recipients.Length == 0)
        {
            return;
        }

        try
        {
            await emailSender.SendAsync(subject, body, recipients);
        }
        catch (Exception ex)
        {
            LogEmailDeliveryException(logger, ex);
        }
    }

    [LoggerMessage(LogLevel.Warning, "Email notification delivery threw an exception and was ignored.")]
    private static partial void LogEmailDeliveryException(ILogger logger, Exception exception);
}
