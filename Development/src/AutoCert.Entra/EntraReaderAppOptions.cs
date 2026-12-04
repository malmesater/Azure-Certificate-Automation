namespace AutoCert.Entra;

/// <summary>
/// Configuration for an OPTIONAL, separate Entra ID app registration used only for read-only
/// Microsoft Graph listing (App Registrations/Enterprise Applications pages, and the daily
/// directory sync) — an alternate bootstrap path for tenants that haven't (yet) admin-consented
/// <c>Application.ReadWrite.OwnedBy</c> on the bot's own managed identity. Bound from
/// <c>AutoCert:EntraReaderApp</c>.
/// </summary>
/// <remarks>
/// The client secret itself is deliberately NOT a property here — it's read directly from Key
/// Vault (<c>entra-reader-app-client-secret</c>) by the DI registration that builds the reader
/// app's <see cref="Microsoft.Graph.GraphServiceClient"/>, never bound from configuration.
/// </remarks>
public sealed class EntraReaderAppOptions
{
    /// <summary>Tenant ID of the reader app. Empty (default) means no reader app is configured.</summary>
    public string? TenantId { get; set; }

    /// <summary>Application (client) ID of the reader app.</summary>
    public string? ApplicationId { get; set; }
}
