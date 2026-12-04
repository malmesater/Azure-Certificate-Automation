using System.Net;
using System.Net.Http.Json;

using AutoCert.App.Options;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCert.App.Notifications;

public partial class WebhookInvoker(IWebhookPayloadBuilderResolver payloadBuilderResolver, IHttpClientFactory httpClientFactory, IOptions<WebhookOptions> options, ILogger<WebhookInvoker> logger)
{
    private readonly WebhookOptions _options = options.Value;

    public Task SendCompletedEventAsync(string certificateName, DateTimeOffset? expirationDate, IEnumerable<string> dnsNames, string acmeEndpoint) =>
        SendToMatchingTargetsAsync(WebhookEvents.Completed, builder => builder.BuildCompleted(certificateName, expirationDate, dnsNames, acmeEndpoint));

    public Task SendFailedEventAsync(string certificateName, IEnumerable<string> dnsNames) =>
        SendToMatchingTargetsAsync(WebhookEvents.Failed, builder => builder.BuildFailed(certificateName, dnsNames));

    public Task SendUpdateAvailableEventAsync(string currentVersion, string latestVersion) =>
        SendToMatchingTargetsAsync(WebhookEvents.UpdateAvailable, builder => builder.BuildUpdateAvailable(currentVersion, latestVersion));

    public Task SendCredentialRotatedEventAsync(string displayName, string objectId, DateTimeOffset? newExpiresAtUtc) =>
        SendToMatchingTargetsAsync(WebhookEvents.CredentialRotated, builder => builder.BuildCredentialRotated(displayName, objectId, newExpiresAtUtc));

    public Task SendCredentialRotationFailedEventAsync(string displayName, string objectId, string error) =>
        SendToMatchingTargetsAsync(WebhookEvents.CredentialRotationFailed, builder => builder.BuildCredentialRotationFailed(displayName, objectId, error));

    public Task SendAutomationFailedEventAsync(string certificateName, string targetType, string targetName, string error) =>
        SendToMatchingTargetsAsync(WebhookEvents.AutomationFailed, builder => builder.BuildAutomationFailed(certificateName, targetType, targetName, error));

    private Task SendToMatchingTargetsAsync(WebhookEvents triggeredEvent, Func<IWebhookPayloadBuilder, object> payloadFactory)
    {
        var matchingTargets = _options.EffectiveTargets.Where(target => (target.Events & triggeredEvent) != 0).ToArray();

        if (matchingTargets.Length == 0)
        {
            return Task.CompletedTask;
        }

        return Task.WhenAll(matchingTargets.Select(target => SendEventAsync(target, payloadFactory)));
    }

    private async Task SendEventAsync(WebhookTarget target, Func<IWebhookPayloadBuilder, object> payloadFactory)
    {
        try
        {
            var builder = payloadBuilderResolver.Resolve(target);
            var payload = payloadFactory(builder);
            var httpClient = httpClientFactory.CreateClient();

            using var response = await httpClient.PostAsJsonAsync(target.Endpoint, payload);

            if (!response.IsSuccessStatusCode)
            {
                var reason = await response.Content.ReadAsStringAsync();

                LogFailedInvokeWebhook(logger, target.Id, response.StatusCode, reason);
            }
        }
        catch (Exception ex)
        {
            LogWebhookDeliveryException(logger, ex, target.Id);
        }
    }

    [LoggerMessage(LogLevel.Warning, "Webhook delivery failed. TargetId: {TargetId}. StatusCode: {ResponseStatusCode}. ResponseBody: {Reason}")]
    private static partial void LogFailedInvokeWebhook(ILogger logger, string targetId, HttpStatusCode responseStatusCode, string reason);

    [LoggerMessage(LogLevel.Warning, "Webhook delivery threw an exception and was ignored. TargetId: {TargetId}")]
    private static partial void LogWebhookDeliveryException(ILogger logger, Exception exception, string targetId);
}
