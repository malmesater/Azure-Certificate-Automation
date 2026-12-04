using AutoCert.App.Models;
using AutoCert.App.Options;
using AutoCert.App.Settings;

using Azure.Core;
using Azure.ResourceManager;
using Azure.ResourceManager.AppService;

using Microsoft.Extensions.Options;

namespace AutoCert.App.Services;

/// <summary>
/// Reads and writes the bot's own configuration, which lives entirely in the Function App's
/// application settings — so every change is an ARM write against this deployment's own site
/// resource, and takes effect on the next restart.
/// </summary>
/// <remarks>
/// Split across partial files by settings area: <c>.Snapshot</c> (read side), and one file per
/// area on the write side — <c>.Acme</c>, <c>.DnsProviders</c>, <c>.Webhooks</c>,
/// <c>.ServiceDesk</c>, <c>.ServiceDeskTargets</c>, <c>.Email</c>, <c>.EmailGroups</c>,
/// <c>.Branding</c>. <see cref="UpdateAsync"/> below is the
/// only place that talks to ARM; every <c>Apply…</c> method is a pure edit of the settings
/// dictionary it is handed.
/// </remarks>
public partial class AppSettingsService(
    ArmClient armClient,
    IOptions<AutoCertOptions> options,
    IOptions<WebhookOptions> webhookOptions,
    IOptions<ServiceDeskOptions> serviceDeskOptions,
    IOptions<EmailOptions> emailOptions)
{
    public SettingsCatalog GetCatalog() => new() { DnsProviders = DnsProviderCatalog.All, ServiceDesks = ServiceDeskProviderCatalog.All };

    /// <summary>
    /// Applies every populated block of <paramref name="request"/> to this deployment's own
    /// application settings in a single ARM write, optionally restarting afterwards so the new
    /// values are picked up.
    /// </summary>
    public async Task UpdateAsync(UpdateSettingsRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (dnsProvider, dnsProviderToRemove) = ResolveDnsProviderDescriptors(request);

        var selfResourceId = new ResourceIdentifier(options.Value.SelfResourceId);
        var site = armClient.GetWebSiteResource(selfResourceId);

        var appSettings = (await site.GetApplicationSettingsAsync(cancellationToken)).Value;
        var properties = appSettings.Properties;

        ApplyAcmeSettings(request, properties);
        ApplyAcmeAccounts(request, properties);
        ApplyWebhookTargets(request, properties);
        ApplyServiceDeskSettings(request, properties);
        ApplyServiceDeskTargets(request, properties);
        ApplyEmailSettings(request, properties);
        ApplyEmailRecipientGroups(request, properties);
        ApplyDnsProviderSettings(request, properties, dnsProvider, dnsProviderToRemove, selfResourceId);
        ApplyBrandingSettings(request, properties);
        ApplyScopeGroups(request, properties);

        await site.UpdateApplicationSettingsAsync(appSettings, cancellationToken);

        if (request.RestartService)
        {
            await site.RestartAsync(cancellationToken: cancellationToken);
        }
    }

    private static Uri ParseAbsoluteUri(string value, string fieldName) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : throw new ArgumentException($"{fieldName} must be an absolute URI.", nameof(value));
}
