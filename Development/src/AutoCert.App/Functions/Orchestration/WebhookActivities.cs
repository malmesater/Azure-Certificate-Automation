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
}
