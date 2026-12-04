namespace AutoCert.Entra;

/// <summary>
/// Configuration for an OPTIONAL, separate Entra ID app registration — living in a DIFFERENT
/// ("sub-") tenant than the one this bot itself is deployed into — used to read and rotate
/// secrets/certificates on App Registrations/Enterprise Applications/App Proxies that live in
/// that other tenant. Bound from <c>AutoCert:EntraSubTenant</c>.
/// </summary>
/// <remarks>
/// <para>
/// Unlike <see cref="EntraReaderAppOptions"/> (which is read-only and lives in the SAME tenant as
/// the bot, only as a bootstrap alternative to admin-consenting the bot's own identity), this app
/// registration is expected to both list AND rotate credentials — it needs the same
/// <c>Application.ReadWrite.OwnedBy</c> permission, admin-consented in the sub-tenant, and must be
/// added as <c>Owner</c> on every object it should rotate there, exactly like the bot's own
/// identity is in its home tenant. See docs/setup/entra-id/installation.md.
/// </para>
/// <para>
/// The client secret itself is deliberately NOT a property here — it's read directly from Key
/// Vault (<c>entra-subtenant-app-client-secret</c>) by the DI registration that builds the
/// sub-tenant app's <see cref="Microsoft.Graph.GraphServiceClient"/>, never bound from configuration.
/// </para>
/// </remarks>
public sealed class EntraSubTenantOptions
{
    /// <summary>Tenant ID of the sub-tenant app. Empty (default) means no sub-tenant is configured.</summary>
    public string? TenantId { get; set; }

    /// <summary>Application (client) ID of the sub-tenant app.</summary>
    public string? ApplicationId { get; set; }

    /// <summary>
    /// Friendly label shown in the web UI's "Tenant" column for every object read from this
    /// tenant (e.g. "Contoso External"). Falls back to a generic "Sub-tenant" label when empty.
    /// </summary>
    public string? DisplayName { get; set; }
}
