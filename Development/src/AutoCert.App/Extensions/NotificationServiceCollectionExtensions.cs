using AutoCert.App.Notifications;
using AutoCert.App.Options;
using AutoCert.Entra.Registry;

using Azure.Core;
using Azure.Data.Tables;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Graph;

namespace AutoCert.App.Extensions;

/// <summary>
/// Registers the outbound notification channels — webhooks (Slack/Teams/generic), service desk
/// tickets (see <see cref="Settings.ServiceDeskProviderCatalog"/>) and email (Microsoft Graph or
/// SMTP). Webhooks and service desks resolve a client per configured target at send time, so
/// several of each can be configured at once; an unconfigured channel is a no-op rather than a
/// startup failure.
/// </summary>
internal static class NotificationServiceCollectionExtensions
{
    public static IServiceCollection AddNotifications(this IServiceCollection services)
    {
        services.AddSingleton<WebhookInvoker>();
        services.AddSingleton<IWebhookPayloadBuilderResolver>(provider =>
            new WebhookPayloadBuilderResolver(provider.GetRequiredService<IOptions<AutoCertOptions>>().Value));

        services.AddSingleton<IServiceDeskAuthenticator, ServiceDeskAuthenticator>();
        services.AddSingleton<IServiceDeskClientResolver, ServiceDeskClientResolver>();
        services.AddSingleton<IServiceDeskTicketRegistry>(CreateTicketRegistry);
        services.AddSingleton<ServiceDeskInvoker>();

        services.AddSingleton<IEmailSender>(provider => EmailSenderFactory.Create(
            provider.GetRequiredService<IOptions<EmailOptions>>().Value,
            provider.GetRequiredService<GraphServiceClient>()));
        services.AddSingleton<EmailInvoker>();
        services.AddSingleton<NotificationTestService>();

        return services;
    }

    /// <summary>
    /// Builds the store that remembers which service desk tickets are open, so a recurring problem
    /// opens one ticket instead of one per occurrence.
    /// </summary>
    /// <remarks>
    /// Shares the storage account and credentials the Entra credential registry is already
    /// configured with — just a different, fixed table name — so this needs no separate deploy-time
    /// configuration, the same arrangement <c>AddEntra</c> uses for the directory snapshot table.
    /// A deployment with neither configured falls back to <see cref="NullServiceDeskTicketRegistry"/>:
    /// every event then opens a ticket, which is how the channel behaved before correlation
    /// existed, rather than failing to start.
    /// </remarks>
    private static IServiceDeskTicketRegistry CreateTicketRegistry(IServiceProvider provider)
    {
        var options = provider.GetRequiredService<IOptions<EntraCredentialRegistryOptions>>().Value;

        if (!string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return new TableStorageServiceDeskTicketRegistry(new TableClient(options.ConnectionString, ServiceDeskTicketTableName));
        }

        if (options.TableServiceUri is not null)
        {
            return new TableStorageServiceDeskTicketRegistry(
                new TableClient(options.TableServiceUri, ServiceDeskTicketTableName, provider.GetRequiredService<TokenCredential>()));
        }

        return new NullServiceDeskTicketRegistry();
    }

    private const string ServiceDeskTicketTableName = "ServiceDeskTickets";
}
