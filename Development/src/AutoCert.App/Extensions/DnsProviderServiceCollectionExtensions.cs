using AutoCert.App.Infrastructure;
using AutoCert.App.Options;
using AutoCert.App.Providers;

using Azure.Core;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AutoCert.App.Extensions;

/// <summary>
/// Registers every DNS provider that has configuration present, so the DNS-01 challenge flow can
/// run several side by side — one certificate's zone can live at a different provider than the
/// next one's. A provider with no configuration is simply not registered.
/// </summary>
internal static class DnsProviderServiceCollectionExtensions
{
    public static IServiceCollection AddDnsProviders(this IServiceCollection services)
    {
        services.AddSingleton<IEnumerable<IDnsProvider>>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<AutoCertOptions>>().Value;
            var environment = provider.GetRequiredService<AzureEnvironment>();
            var tokenCredential = provider.GetRequiredService<TokenCredential>();

            // Each Azure-backed provider may point at its own user-assigned identity instead of
            // the bot's own — for zones in a subscription the bot itself has no access to.
            TokenCredential CredentialFor(string? managedIdentityClientId) =>
                string.IsNullOrWhiteSpace(managedIdentityClientId)
                    ? tokenCredential
                    : AzureClientServiceCollectionExtensions.CreateManagedIdentityCredential(environment, managedIdentityClientId);

            var dnsProviders = new List<IDnsProvider>();

            dnsProviders.TryAdd(options.Akamai, o => new AkamaiEdgeDnsProvider(o));
            dnsProviders.TryAdd(options.AzureDns, o => new AzureDnsProvider(o, environment, CredentialFor(o.ManagedIdentityClientId)));
            dnsProviders.TryAdd(options.AzurePrivateDns, o => new AzurePrivateDnsProvider(o, environment, CredentialFor(o.ManagedIdentityClientId)));
            dnsProviders.TryAdd(options.Cloudflare, o => new CloudflareProvider(o));
            dnsProviders.TryAdd(options.CustomDns, o => new CustomDnsProvider(o));
            dnsProviders.TryAdd(options.DnsMadeEasy, o => new DnsMadeEasyProvider(o));
            dnsProviders.TryAdd(options.GandiLiveDns, o => new GandiLiveDnsProvider(o));
            dnsProviders.TryAdd(options.GoDaddy, o => new GoDaddyProvider(o));
            dnsProviders.TryAdd(options.GoogleDns, o => new GoogleDnsProvider(o, CredentialFor(o.ManagedIdentityClientId)));
            dnsProviders.TryAdd(options.IonosDns, o => new IonosDnsProvider(o));
            dnsProviders.TryAdd(options.Ovh, o => new OvhProvider(o));
            dnsProviders.TryAdd(options.PowerDns, o => new PowerDnsProvider(o));
            dnsProviders.TryAdd(options.Regfish, o => new RegfishProvider(o));
            dnsProviders.TryAdd(options.Route53, o => new Route53Provider(o, CredentialFor(o.ManagedIdentityClientId)));
            dnsProviders.TryAdd(options.TransIp, o => new TransIpProvider(options, o, tokenCredential));
            dnsProviders.TryAdd(options.UnitedDomains, o => new UnitedDomainsProvider(o));

            if (dnsProviders.Count == 0)
            {
                throw new NotSupportedException("No DNS provider is configured. Configure one before starting AutoCert.");
            }

            return dnsProviders;
        });

        return services;
    }

    /// <summary>Adds <paramref name="factory"/>'s provider only when its options section is present.</summary>
    public static void TryAdd<TOption>(this IList<IDnsProvider> dnsProviders, TOption? options, Func<TOption, IDnsProvider> factory)
    {
        if (options is not null)
        {
            dnsProviders.Add(factory(options));
        }
    }
}
