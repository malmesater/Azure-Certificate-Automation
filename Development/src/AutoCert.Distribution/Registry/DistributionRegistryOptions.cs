namespace AutoCert.Distribution.Registry;

/// <summary>
/// Configuration for the distribution target registry backend.
/// Bound from <c>AutoCert:Distribution:Registry</c>.
/// </summary>
public sealed class DistributionRegistryOptions
{
    /// <summary>Name of the table used for target registrations. Defaults to <c>DistributionTargets</c>.</summary>
    public string TableName { get; set; } = "DistributionTargets";

    /// <summary>
    /// Connection string for the storage account that hosts the registry table.
    /// Set for local development (e.g. Azurite) or when connection-string auth is preferred.
    /// If empty, <see cref="TableServiceUri"/> is used together with a Managed Identity credential.
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// URI of the Table Storage service (for example <c>https://acmereg.table.core.windows.net</c>)
    /// used together with Managed Identity when <see cref="ConnectionString"/> is empty.
    /// </summary>
    public Uri? TableServiceUri { get; set; }
}
