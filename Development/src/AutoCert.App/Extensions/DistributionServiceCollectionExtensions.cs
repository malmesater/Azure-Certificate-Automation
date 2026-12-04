using Azure.Core;
using Azure.Data.Tables;

using AutoCert.App.Infrastructure;
using AutoCert.Distribution;
using AutoCert.Distribution.Registry;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AutoCert.App.Extensions;

/// <summary>Service-collection helpers for wiring the distribution stack.</summary>
public static class DistributionServiceCollectionExtensions
{
    /// <summary>
    /// Registers the distribution registry, the registration service, and the built-in
    /// <see cref="NullDistributor"/>, <see cref="AzureAppServiceDistributor"/>,
    /// <see cref="AzureFrontDoorDistributor"/>, <see cref="AzureApplicationGatewayDistributor"/>,
    /// <see cref="AzureApiManagementDistributor"/>, <see cref="AzureContainerAppsDistributor"/>,
    /// <see cref="AzureKubernetesDistributor"/>, <see cref="AzureArcLinuxDistributor"/>,
    /// <see cref="AzureArcWindowsDistributor"/>, <see cref="AzureVirtualMachineLinuxDistributor"/>,
    /// and <see cref="AzureVirtualMachineWindowsDistributor"/>.
    /// </summary>
    public static IServiceCollection AddDistribution(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<DistributionRegistryOptions>()
                .Bind(configuration.GetSection("AutoCert:Distribution:Registry"));

        // Only SelfResourceId (shared with AutoCertOptions) is read from this section.
        services.AddOptions<AzureDistributorOptions>()
                .Bind(configuration.GetSection("AutoCert"));

        services.AddSingleton<TableClient>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<DistributionRegistryOptions>>().Value;

            if (!string.IsNullOrWhiteSpace(options.ConnectionString))
            {
                return new TableClient(options.ConnectionString, options.TableName);
            }

            if (options.TableServiceUri is null)
            {
                throw new InvalidOperationException(
                    "Distribution registry is not configured. Set either AutoCert:Distribution:Registry:ConnectionString or AutoCert:Distribution:Registry:TableServiceUri.");
            }

            var credential = provider.GetRequiredService<TokenCredential>();
            return new TableClient(options.TableServiceUri, options.TableName, credential);
        });

        services.AddSingleton<IDistributionTargetRegistry>(provider => new TableStorageDistributionTargetRegistry(
            provider.GetRequiredService<TableClient>(),
            provider.GetRequiredService<KeyVaultRegistry>().Home.Name));
        services.AddSingleton<DistributionRegistrationService>();

        // Always-on distributor useful for wiring tests, kept alongside real target distributors.
        services.AddSingleton<ICertificateDistributor, NullDistributor>();
        services.AddSingleton<ICertificateDistributor, AzureAppServiceDistributor>();
        services.AddSingleton<ICertificateDistributor, AzureFrontDoorDistributor>();
        services.AddSingleton<ICertificateDistributor, AzureApplicationGatewayDistributor>();
        services.AddSingleton<ICertificateDistributor, AzureApiManagementDistributor>();
        services.AddSingleton<ICertificateDistributor, AzureContainerAppsDistributor>();
        services.AddSingleton<ICertificateDistributor, AzureKubernetesDistributor>();
        services.AddSingleton<ICertificateDistributor, AzureArcLinuxDistributor>();
        services.AddSingleton<ICertificateDistributor, AzureArcWindowsDistributor>();
        services.AddSingleton<ICertificateDistributor, AzureVirtualMachineLinuxDistributor>();
        services.AddSingleton<ICertificateDistributor, AzureVirtualMachineWindowsDistributor>();

        return services;
    }
}
