using AutoCert.App.Infrastructure;
using AutoCert.App.Options;

using Azure.Core;
using Azure.Identity;
using Azure.ResourceManager;
using Azure.Storage.Blobs;

using DnsClient;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AutoCert.App.Extensions;

/// <summary>
/// Registers the Azure SDK clients the whole app shares — all of them built from the bot's own
/// managed identity and the sovereign-cloud endpoints <see cref="AzureEnvironment"/> resolves, so
/// no component ever constructs one itself.
/// </summary>
internal static class AzureClientServiceCollectionExtensions
{
    /// <summary>Blob container holding the ACME account/order state (see <c>BlobAcmeStateStore</c>).</summary>
    private const string AcmeStateContainerName = "autocert-state";

    public static IServiceCollection AddAzureClients(this IServiceCollection services)
    {
        services.AddSingleton(provider =>
            AzureEnvironment.Get(provider.GetRequiredService<IOptions<AutoCertOptions>>().Value.Environment));

        services.AddSingleton<TokenCredential>(provider =>
        {
            var environment = provider.GetRequiredService<AzureEnvironment>();
            var options = provider.GetRequiredService<IOptions<AutoCertOptions>>().Value;

            return CreateManagedIdentityCredential(environment, options.ManagedIdentityClientId);
        });

        services.AddSingleton<KeyVaultRegistry>();

        // Home-vault CertificateClient/SecretClient stay directly injectable for every consumer that
        // hasn't yet been migrated to resolve a vault by name through KeyVaultRegistry — same clients
        // KeyVaultRegistry.GetHomeClients() would hand out, just resolved once here instead of at each
        // call site.
        services.AddSingleton(provider => provider.GetRequiredService<KeyVaultRegistry>().GetHomeClients().Certificates);

        services.AddSingleton(provider => provider.GetRequiredService<KeyVaultRegistry>().GetHomeClients().Secrets);

        services.AddSingleton(provider =>
        {
            var environment = provider.GetRequiredService<AzureEnvironment>();

            return new ArmClient(
                provider.GetRequiredService<TokenCredential>(),
                defaultSubscriptionId: null,
                new ArmClientOptions { Environment = environment.ResourceManager });
        });

        services.AddSingleton(provider => CreateAcmeStateContainerClient(
            provider.GetRequiredService<AzureEnvironment>(),
            provider.GetRequiredService<IConfiguration>()));

        services.AddSingleton(provider =>
        {
            var options = provider.GetRequiredService<IOptions<AutoCertOptions>>().Value;

            // Public resolvers by default: the DNS-01 pre-checks need to see what the world sees,
            // not what a platform-internal resolver has cached.
            var lookupClientOptions = options.UseSystemNameServer
                ? new LookupClientOptions()
                : new LookupClientOptions(NameServer.GooglePublicDns, NameServer.GooglePublicDns2);

            lookupClientOptions.UseCache = false;
            lookupClientOptions.UseRandomNameServer = true;

            return new LookupClient(lookupClientOptions);
        });

        return services;
    }

    /// <summary>
    /// A managed identity credential for <paramref name="managedIdentityClientId"/>, or the
    /// system-assigned identity when no client id is configured. Shared by the app-wide credential
    /// above and by each DNS provider that can be pointed at its own user-assigned identity.
    /// </summary>
    public static TokenCredential CreateManagedIdentityCredential(AzureEnvironment environment, string? managedIdentityClientId)
    {
        var managedIdentityId = string.IsNullOrWhiteSpace(managedIdentityClientId)
            ? ManagedIdentityId.SystemAssigned
            : ManagedIdentityId.FromUserAssignedClientId(managedIdentityClientId);

        return new ManagedIdentityCredential(new ManagedIdentityCredentialOptions(managedIdentityId)
        {
            AuthorityHost = environment.AuthorityHost
        });
    }

    /// <summary>
    /// The app's own storage account, reached by connection string when one is configured and by
    /// managed identity otherwise — see <see cref="AzureWebJobsStorageSettings"/> for the identity
    /// form's settings shape.
    /// </summary>
    private static BlobContainerClient CreateAcmeStateContainerClient(AzureEnvironment environment, IConfiguration configuration)
    {
        var storageSettings = AzureWebJobsStorageSettings.FromConfiguration(configuration);

        if (!string.IsNullOrWhiteSpace(storageSettings.ConnectionString))
        {
            return new BlobContainerClient(storageSettings.ConnectionString, AcmeStateContainerName);
        }

        var blobServiceUri = new Uri(storageSettings.GetBlobServiceUri().TrimEnd('/') + "/");

        return new BlobContainerClient(
            new Uri(blobServiceUri, AcmeStateContainerName),
            CreateManagedIdentityCredential(environment, storageSettings.ClientId));
    }
}
