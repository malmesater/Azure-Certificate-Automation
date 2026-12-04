using AutoCert.App.Models;
using AutoCert.Distribution;

using Azure.ResourceManager;
using Azure.ResourceManager.Resources;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCert.App.Services;

/// <summary>
/// Lists the Azure resources of one distribution target type that the bot's own identity can see,
/// so the web UI can offer them as a pick-list instead of free-text subscription/resource
/// group/name fields. ARM trims every list call to what the caller may read, and each target
/// type's deployment-granted role (Website Contributor, Network Contributor, CDN Profile
/// Contributor, ...) includes read, so the result is exactly the set of resources the bot could
/// distribute to — nothing it couldn't administer anyway. Queried live on every call, so a
/// role granted (or revoked) in Azure shows up as soon as RBAC propagates.
/// </summary>
public partial class AzureResourceQueryService(
    ArmClient armClient,
    IOptions<AzureDistributorOptions> distributorOptions,
    ILogger<AzureResourceQueryService> logger)
{
    /// <summary>
    /// Web UI target-type category (see ClientApp/src/utils/targetTypes.ts's TargetTypeCategory)
    /// to ARM resource type. "virtual-machine" is resolved separately because it depends on the
    /// platform (native Azure VM or Azure Arc).
    /// </summary>
    private static readonly Dictionary<string, string> ResourceTypesByCategory = new(StringComparer.OrdinalIgnoreCase)
    {
        ["app-service"] = "Microsoft.Web/sites",
        ["front-door"] = "Microsoft.Cdn/profiles",
        ["app-gateway"] = "Microsoft.Network/applicationGateways",
        ["api-management"] = "Microsoft.ApiManagement/service",
        ["container-apps"] = "Microsoft.App/containerApps",
        ["aks"] = "Microsoft.ContainerService/managedClusters",
    };

    /// <summary>The ARM resource type for a web UI category, or null for an unknown category.</summary>
    public static string? ResolveResourceType(string? category, string? vmPlatform)
    {
        if (string.Equals(category, "virtual-machine", StringComparison.OrdinalIgnoreCase))
        {
            return string.Equals(vmPlatform, "arc", StringComparison.OrdinalIgnoreCase)
                ? "Microsoft.HybridCompute/machines"
                : "Microsoft.Compute/virtualMachines";
        }

        return category is not null && ResourceTypesByCategory.TryGetValue(category, out var resourceType) ? resourceType : null;
    }

    public async Task<IReadOnlyList<AzureResourceItem>> ListAsync(string resourceType, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceType);

        var subscriptions = new List<SubscriptionResource>();

        await foreach (var subscription in armClient.GetSubscriptions().GetAllAsync(cancellationToken).ConfigureAwait(false))
        {
            subscriptions.Add(subscription);
        }

        // One failing subscription (throttled, or a role removed mid-call) shouldn't hide the
        // resources the bot can still see in every other subscription.
        var perSubscription = await Task.WhenAll(subscriptions.Select(async subscription =>
        {
            try
            {
                var items = new List<AzureResourceItem>();

                await foreach (var resource in subscription.GetGenericResourcesAsync(filter: $"resourceType eq '{resourceType}'", cancellationToken: cancellationToken).ConfigureAwait(false))
                {
                    var id = resource.Id;

                    items.Add(new AzureResourceItem
                    {
                        Id = id.ToString(),
                        Name = id.Name,
                        ResourceGroup = id.ResourceGroupName ?? string.Empty,
                        SubscriptionId = id.SubscriptionId ?? subscription.Data.SubscriptionId,
                        SubscriptionName = subscription.Data.DisplayName,
                        Location = resource.Data.Location.ToString(),
                    });
                }

                return items;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogSubscriptionListFailed(logger, ex, subscription.Data.SubscriptionId, resourceType);
                return [];
            }
        })).ConfigureAwait(false);

        // The bot's own Function App is a Microsoft.Web/sites resource it holds roles on, but never a
        // meaningful distribution target.
        var selfResourceId = distributorOptions.Value.SelfResourceId;

        return perSubscription
            .SelectMany(items => items)
            .Where(item => !string.Equals(item.Id, selfResourceId, StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.ResourceGroup, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    [LoggerMessage(LogLevel.Warning, "Listing {ResourceType} resources failed in subscription {SubscriptionId}; skipping it.")]
    private static partial void LogSubscriptionListFailed(ILogger logger, Exception exception, string subscriptionId, string resourceType);
}
