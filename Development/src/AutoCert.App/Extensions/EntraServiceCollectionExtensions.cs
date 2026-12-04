using AutoCert.App.Infrastructure;
using AutoCert.App.Services.Entra;
using AutoCert.Entra;
using AutoCert.Entra.Registry;

using Azure;
using Azure.Core;
using Azure.Data.Tables;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Graph;

namespace AutoCert.App.Extensions;

/// <summary>Service-collection helpers for wiring the Entra ID credential-rotation stack.</summary>
public static class EntraServiceCollectionExtensions
{
    /// <summary>Fixed Key Vault secret name the optional reader app's client secret is written under — see deploy/bot/modules/keyvault_secret.bicep.</summary>
    private const string ReaderAppSecretName = "entra-reader-app-client-secret";

    /// <summary>Fixed Key Vault secret name the optional sub-tenant app's client secret is written under — see deploy/bot/modules/keyvault_secret.bicep.</summary>
    private const string SubTenantAppSecretName = "entra-subtenant-app-client-secret";

    /// <summary>
    /// Table name for the persisted, tenant-wide directory snapshot (see
    /// <see cref="IEntraDirectorySnapshotRegistry"/>) — deliberately not independently
    /// configurable; it shares the same storage account/credentials as
    /// <see cref="EntraCredentialRegistryOptions"/>, just a different table.
    /// </summary>
    private const string DirectorySnapshotTableName = "EntraDirectorySnapshot";

    /// <summary>
    /// Registers the Entra credential registry, the registration service, the Graph-backed
    /// <see cref="IEntraDirectoryService"/>, a <see cref="GraphServiceClient"/> authenticated
    /// as the bot's own <see cref="TokenCredential"/>, and an optional second
    /// <see cref="EntraReaderGraphClient"/> authenticated as a separate reader app (see
    /// <see cref="EntraReaderAppOptions"/> and docs/setup/entra-id/installation.md) for tenant-wide listing calls.
    /// </summary>
    public static IServiceCollection AddEntraCredentials(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<EntraCredentialRegistryOptions>()
                .Bind(configuration.GetSection("AutoCert:Entra:Registry"));

        services.AddOptions<EntraReaderAppOptions>()
                .Bind(configuration.GetSection("AutoCert:EntraReaderApp"));

        services.AddOptions<EntraSubTenantOptions>()
                .Bind(configuration.GetSection("AutoCert:EntraSubTenant"));

        // Deliberately not registered as a DI-visible TableClient singleton — AddDistribution
        // already registers one (for the DistributionTargets table), and a second unkeyed
        // singleton of the same CLR type would silently shadow it for any consumer that resolves
        // TableClient directly. Built inline here and captured only by the registry below.
        services.AddSingleton<IEntraCredentialRegistry>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<EntraCredentialRegistryOptions>>().Value;

            TableClient tableClient;

            if (!string.IsNullOrWhiteSpace(options.ConnectionString))
            {
                tableClient = new TableClient(options.ConnectionString, options.TableName);
            }
            else if (options.TableServiceUri is not null)
            {
                var credential = provider.GetRequiredService<TokenCredential>();
                tableClient = new TableClient(options.TableServiceUri, options.TableName, credential);
            }
            else
            {
                throw new InvalidOperationException(
                    "Entra credential registry is not configured. Set either AutoCert:Entra:Registry:ConnectionString or AutoCert:Entra:Registry:TableServiceUri.");
            }

            return new TableStorageEntraCredentialRegistry(tableClient);
        });

        // Shares the same storage account/credentials as the registry above (via
        // EntraCredentialRegistryOptions) — just a different, fixed table name — so no separate
        // deploy-time configuration is needed for this feature.
        services.AddSingleton<IEntraDirectorySnapshotRegistry>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<EntraCredentialRegistryOptions>>().Value;

            TableClient tableClient;

            if (!string.IsNullOrWhiteSpace(options.ConnectionString))
            {
                tableClient = new TableClient(options.ConnectionString, DirectorySnapshotTableName);
            }
            else if (options.TableServiceUri is not null)
            {
                var credential = provider.GetRequiredService<TokenCredential>();
                tableClient = new TableClient(options.TableServiceUri, DirectorySnapshotTableName, credential);
            }
            else
            {
                throw new InvalidOperationException(
                    "Entra credential registry is not configured. Set either AutoCert:Entra:Registry:ConnectionString or AutoCert:Entra:Registry:TableServiceUri.");
            }

            return new TableStorageEntraDirectorySnapshotRegistry(tableClient);
        });

        services.AddSingleton<EntraCredentialRegistrationService>();

        services.AddSingleton(provider =>
        {
            var credential = provider.GetRequiredService<TokenCredential>();
            return new GraphServiceClient(credential, ["https://graph.microsoft.com/.default"]);
        });

        // Optional second Graph client, authenticated as a separate reader app instead of the
        // bot's own managed identity — see EntraReaderAppOptions/EntraReaderGraphClient. Falls
        // back to Client == null (and therefore to the bot's own client, in
        // GraphEntraDirectoryService) whenever the reader app isn't configured, or its Key Vault
        // secret hasn't been provisioned yet.
        services.AddSingleton(provider =>
        {
            var options = provider.GetRequiredService<IOptions<EntraReaderAppOptions>>().Value;

            if (string.IsNullOrWhiteSpace(options.TenantId) || string.IsNullOrWhiteSpace(options.ApplicationId))
            {
                return new EntraReaderGraphClient(null);
            }

            var logger = provider.GetRequiredService<ILogger<EntraReaderGraphClient>>();
            var secretClient = provider.GetRequiredService<SecretClient>();

            string? clientSecret;

            try
            {
                clientSecret = secretClient.GetSecret(ReaderAppSecretName).Value.Value;
            }
            catch (RequestFailedException ex) when (ex.Status == 404)
            {
                logger.LogInformation(
                    "Entra reader app TenantId/ApplicationId are configured, but its Key Vault secret '{SecretName}' was not found. Falling back to the bot's own managed identity for Graph reads.",
                    ReaderAppSecretName);
                return new EntraReaderGraphClient(null);
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "Failed to read the Entra reader app's Key Vault secret '{SecretName}'. Falling back to the bot's own managed identity for Graph reads.",
                    ReaderAppSecretName);
                return new EntraReaderGraphClient(null);
            }

            if (string.IsNullOrWhiteSpace(clientSecret))
            {
                return new EntraReaderGraphClient(null);
            }

            var environment = provider.GetRequiredService<AzureEnvironment>();
            var credential = new ClientSecretCredential(options.TenantId, options.ApplicationId, clientSecret, new ClientSecretCredentialOptions
            {
                AuthorityHost = environment.AuthorityHost
            });

            return new EntraReaderGraphClient(new GraphServiceClient(credential, ["https://graph.microsoft.com/.default"]));
        });

        // Optional sub-tenant Graph client, authenticated as a separate app registration living in
        // a DIFFERENT tenant than the bot itself — see EntraSubTenantOptions/EntraSubTenantGraphClient.
        // Unlike the reader app above, this one is used for BOTH reads and writes (rotation) on
        // EntraCredentialTarget rows with IsSubTenant set; Client/Credential stay null (and every
        // IsSubTenant target simply fails rotation with an explanatory error) whenever it isn't
        // configured, or its Key Vault secret hasn't been provisioned yet.
        services.AddSingleton(provider =>
        {
            var options = provider.GetRequiredService<IOptions<EntraSubTenantOptions>>().Value;
            var displayName = string.IsNullOrWhiteSpace(options.DisplayName) ? "Sub-tenant" : options.DisplayName;

            if (string.IsNullOrWhiteSpace(options.TenantId) || string.IsNullOrWhiteSpace(options.ApplicationId))
            {
                return new EntraSubTenantGraphClient(null, null, displayName);
            }

            var logger = provider.GetRequiredService<ILogger<EntraSubTenantGraphClient>>();
            var secretClient = provider.GetRequiredService<SecretClient>();

            string? clientSecret;

            try
            {
                clientSecret = secretClient.GetSecret(SubTenantAppSecretName).Value.Value;
            }
            catch (RequestFailedException ex) when (ex.Status == 404)
            {
                logger.LogInformation(
                    "Entra sub-tenant app TenantId/ApplicationId are configured, but its Key Vault secret '{SecretName}' was not found. Sub-tenant rotation targets will fail until it is provisioned.",
                    SubTenantAppSecretName);
                return new EntraSubTenantGraphClient(null, null, displayName);
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "Failed to read the Entra sub-tenant app's Key Vault secret '{SecretName}'. Sub-tenant rotation targets will fail until it can be read.",
                    SubTenantAppSecretName);
                return new EntraSubTenantGraphClient(null, null, displayName);
            }

            if (string.IsNullOrWhiteSpace(clientSecret))
            {
                return new EntraSubTenantGraphClient(null, null, displayName);
            }

            var environment = provider.GetRequiredService<AzureEnvironment>();
            var subTenantCredential = new ClientSecretCredential(options.TenantId, options.ApplicationId, clientSecret, new ClientSecretCredentialOptions
            {
                AuthorityHost = environment.AuthorityHost
            });

            return new EntraSubTenantGraphClient(
                new GraphServiceClient(subTenantCredential, ["https://graph.microsoft.com/.default"]), subTenantCredential, displayName);
        });

        services.AddSingleton<IEntraDirectoryService, GraphEntraDirectoryService>();
        services.AddSingleton<EntraDirectorySyncService>();

        return services;
    }
}
