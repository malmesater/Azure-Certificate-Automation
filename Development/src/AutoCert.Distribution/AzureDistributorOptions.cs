namespace AutoCert.Distribution;

/// <summary>
/// Shared options for the Azure-resource distributors (<see cref="AzureAppServiceDistributor"/>,
/// <see cref="AzureFrontDoorDistributor"/>, ...). Bound from the same <c>"AutoCert"</c>
/// configuration section as <c>AutoCertOptions</c> in the App project —
/// <see cref="SelfResourceId"/> is the one property both types read, kept in sync by binding to
/// the same section rather than sharing a type (Distribution cannot reference App).
/// </summary>
public sealed class AzureDistributorOptions
{
    /// <summary>
    /// Full ARM resource ID of this Function App. Its subscription is the default for targets
    /// that leave <see cref="DistributionTarget.SubscriptionId"/> blank.
    /// </summary>
    public string SelfResourceId { get; set; } = string.Empty;
}
