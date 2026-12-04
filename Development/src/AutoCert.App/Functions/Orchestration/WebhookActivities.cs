using AutoCert.App.Notifications;
using AutoCert.App.Options;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Options;

namespace AutoCert.App.Functions.Orchestration;

public class WebhookActivities(
    WebhookInvoker webhookInvoker,
    ServiceDeskInvoker serviceDeskInvoker,
    EmailInvoker emailInvoker,
    IOptions<AutoCertOptions> options)
{
    private readonly AutoCertOptions _options = options.Value;

    [Function(nameof(SendCompletedEvent))]
    public Task SendCompletedEvent([ActivityTrigger] (string, DateTimeOffset?, IReadOnlyList<string>) input)
    {
        var (certificateName, expirationDate, dnsNames) = input;

        return Task.WhenAll(
            webhookInvoker.SendCompletedEventAsync(certificateName, expirationDate, dnsNames, _options.RequireEndpoint().Host),
            serviceDeskInvoker.SendCompletedEventAsync(certificateName, expirationDate, dnsNames, _options.RequireEndpoint().Host),
            emailInvoker.SendCompletedEventAsync(certificateName, expirationDate, dnsNames, _options.RequireEndpoint().Host));
    }

    [Function(nameof(SendFailedEvent))]
    public Task SendFailedEvent([ActivityTrigger] (string, IReadOnlyList<string>) input)
    {
        var (certificateName, dnsNames) = input;

        return Task.WhenAll(
            webhookInvoker.SendFailedEventAsync(certificateName, dnsNames),
            serviceDeskInvoker.SendFailedEventAsync(certificateName, dnsNames),
            emailInvoker.SendFailedEventAsync(certificateName, dnsNames));
    }

    /// <summary>
    /// Pushing a renewed certificate to one automation target failed. Webhooks and e-mail get the
    /// event; the service desk gets a ticket correlated on the target, so a machine that keeps
    /// failing opens one ticket rather than one per run.
    /// </summary>
    [Function(nameof(SendAutomationFailedEvent))]
    public Task SendAutomationFailedEvent([ActivityTrigger] AutomationNotificationInput input) =>
        Task.WhenAll(
            webhookInvoker.SendAutomationFailedEventAsync(input.CertificateName, input.TargetType, input.TargetName, input.Error ?? string.Empty),
            serviceDeskInvoker.SendAutomationFailedEventAsync(input.CertificateName, input.TargetId, input.TargetType, input.TargetName, input.Error ?? string.Empty),
            emailInvoker.SendAutomationFailedEventAsync(input.CertificateName, input.TargetType, input.TargetName, input.Error ?? string.Empty));

    /// <summary>An automation target that failed before is fine again — close its open service desk ticket.</summary>
    [Function(nameof(SendAutomationRecovered))]
    public Task SendAutomationRecovered([ActivityTrigger] AutomationNotificationInput input) =>
        serviceDeskInvoker.SendAutomationRecoveredAsync(input.CertificateName, input.TargetId, input.TargetName);
}

/// <summary>What the automation notification activities need to describe one target's outcome.</summary>
public sealed record AutomationNotificationInput(string CertificateName, string TargetId, string TargetType, string TargetName, string? Error = null);
