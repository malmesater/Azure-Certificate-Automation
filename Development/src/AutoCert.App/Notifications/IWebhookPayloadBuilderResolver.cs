using AutoCert.App.Options;

namespace AutoCert.App.Notifications;

/// <summary>
/// Resolves the right <see cref="IWebhookPayloadBuilder"/> for a given target — needed because
/// each configured <see cref="WebhookTarget"/> can have its own <see cref="WebhookPayloadType"/>,
/// so the builder can no longer be chosen once at DI-registration time for the whole app (that
/// only worked back when there was exactly one webhook endpoint).
/// </summary>
public interface IWebhookPayloadBuilderResolver
{
    IWebhookPayloadBuilder Resolve(WebhookTarget target);
}

internal sealed class WebhookPayloadBuilderResolver(AutoCertOptions autocertOptions) : IWebhookPayloadBuilderResolver
{
    public IWebhookPayloadBuilder Resolve(WebhookTarget target) =>
        WebhookPayloadBuilderFactory.Create(autocertOptions, target.PayloadType, target.Endpoint);
}
