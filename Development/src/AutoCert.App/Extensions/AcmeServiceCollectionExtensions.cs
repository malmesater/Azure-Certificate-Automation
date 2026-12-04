using System.Text.Json;

using AutoCert.App.Acme;
using AutoCert.App.Options;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AutoCert.App.Extensions;

/// <summary>
/// Registers the app's own configuration root (<see cref="AutoCertOptions"/>) and the ACME
/// account/order state store that sits behind <c>AcmeClientFactory</c>.
/// </summary>
internal static class AcmeServiceCollectionExtensions
{
    private static readonly JsonSerializerOptions s_caseInsensitiveJsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static IServiceCollection AddAutoCertOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AutoCertOptions>()
                .Bind(configuration.GetSection("AutoCert"))
                .PostConfigure(options =>
                {
                    if (!string.IsNullOrWhiteSpace(options.AccountsJson))
                    {
                        // Multiple ACME accounts are stored as one JSON app setting rather than an
                        // indexed section, so they survive a settings round-trip through the portal.
                        // A malformed value must not take the whole app down at startup.
                        try
                        {
                            options.Accounts = JsonSerializer.Deserialize<List<AcmeAccountOptions>>(options.AccountsJson) ?? [];
                        }
                        catch (JsonException)
                        {
                            options.Accounts = [];
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(options.ScopeGroupsJson))
                    {
                        try
                        {
                            options.ScopeGroups = JsonSerializer.Deserialize<List<ScopeGroupOptions>>(options.ScopeGroupsJson) ?? [];
                        }
                        catch (JsonException)
                        {
                            options.ScopeGroups = [];
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(options.ManagedKeyVaultsJson))
                    {
                        try
                        {
                            // Unlike AccountsJson/ScopeGroupsJson (written by this app's own AppSettingsService,
                            // so both sides already agree on PascalCase), this JSON is produced by bicep's
                            // string() function with camelCase keys — case-insensitive matching is required.
                            options.ManagedKeyVaults = JsonSerializer.Deserialize<List<ManagedKeyVaultOptions>>(
                                options.ManagedKeyVaultsJson,
                                s_caseInsensitiveJsonOptions) ?? [];
                        }
                        catch (JsonException)
                        {
                            options.ManagedKeyVaults = [];
                        }
                    }
                })
                .ValidateDataAnnotations();

        services.AddWebhookOptions(configuration.GetSection("AutoCert:Webhook"));
        services.AddServiceDeskOptions(configuration.GetSection("AutoCert:ServiceDesk"));
        services.AddEmailOptions(configuration.GetSection("AutoCert:Email"));

        return services;
    }

    public static IServiceCollection AddAcmeStateStore(this IServiceCollection services)
    {
        services.AddSingleton<BlobAcmeStateStore>();
        services.AddSingleton<FileSystemAcmeStateStore>();

        // A Consumption/Elastic Premium plan mounts an Azure Files content share, which the
        // file-system store can use directly; a plan without one has to fall back to blobs.
        services.AddSingleton<IAcmeStateStore>(provider =>
        {
            var configuration = provider.GetRequiredService<IConfiguration>();

            return HasAzureFilesContentShare(configuration)
                ? provider.GetRequiredService<FileSystemAcmeStateStore>()
                : provider.GetRequiredService<BlobAcmeStateStore>();
        });

        services.AddSingleton<AcmeClientFactory>();

        return services;
    }

    private static bool HasAzureFilesContentShare(IConfiguration configuration)
        => !string.IsNullOrEmpty(configuration["WEBSITE_CONTENTAZUREFILECONNECTIONSTRING"])
           || !string.IsNullOrEmpty(configuration["WEBSITE_CONTENTSHARE"]);
}
