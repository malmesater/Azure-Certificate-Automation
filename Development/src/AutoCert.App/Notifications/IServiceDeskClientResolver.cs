using AutoCert.App.Options;
using AutoCert.App.Settings;

namespace AutoCert.App.Notifications;

/// <summary>
/// Resolves the right <see cref="IServiceDeskClient"/> for a given target — needed because each
/// configured <see cref="ServiceDeskTarget"/> can name its own provider, so the client can no
/// longer be chosen once at DI-registration time for the whole app (that only worked back when
/// exactly one service desk could be configured). Mirrors
/// <see cref="IWebhookPayloadBuilderResolver"/>.
/// </summary>
public interface IServiceDeskClientResolver
{
    IServiceDeskClient Resolve(ServiceDeskTarget target);
}

internal sealed class ServiceDeskClientResolver(IHttpClientFactory httpClientFactory, IServiceDeskAuthenticator authenticator) : IServiceDeskClientResolver
{
    public IServiceDeskClient Resolve(ServiceDeskTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);

        var descriptor = ServiceDeskProviderCatalog.Find(target.ProviderKey);

        // A target naming a provider this build has no client for is inert rather than fatal: the
        // options validation already rejects unknown keys at startup, so reaching this means a
        // catalog entry exists without a client, which must not take down the event that fired.
        return descriptor?.Key switch
        {
            "Jira" => new JiraServiceDeskClient(descriptor, target, httpClientFactory, authenticator),
            "Zendesk" => new ZendeskServiceDeskClient(descriptor, target, httpClientFactory, authenticator),
            // Freshservice and Freshdesk share a request shape, so they share a client.
            "Freshservice" or "Freshdesk" => new FreshworksServiceDeskClient(descriptor, target, httpClientFactory, authenticator),
            "Topdesk" => new TopdeskServiceDeskClient(descriptor, target, httpClientFactory, authenticator),
            "ServiceNow" => new ServiceNowServiceDeskClient(descriptor, target, httpClientFactory, authenticator),
            "Zammad" => new ZammadServiceDeskClient(descriptor, target, httpClientFactory, authenticator),
            "GenericRest" => new GenericRestServiceDeskClient(descriptor, target, httpClientFactory, authenticator),
            _ => NullServiceDeskClient.Instance
        };
    }

    private sealed class NullServiceDeskClient : IServiceDeskClient
    {
        public static readonly NullServiceDeskClient Instance = new();

        public Task<string?> CreateTicketAsync(ServiceDeskTicket ticket, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
