namespace AutoCert.Entra.Registry;

/// <summary>
/// Configuration for the Entra credential registry backend.
/// Bound from <c>AutoCert:Entra:Registry</c>.
/// </summary>
public sealed class EntraCredentialRegistryOptions
{
    /// <summary>Name of the table used for credential registrations. Defaults to <c>EntraCredentials</c>.</summary>
    public string TableName { get; set; } = "EntraCredentials";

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
