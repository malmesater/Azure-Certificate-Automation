using Azure.Core;

using Microsoft.Graph;

namespace AutoCert.App.Services.Entra;

/// <summary>
/// Optional secondary <see cref="GraphServiceClient"/>, authenticated as a separate app
/// registration living in a DIFFERENT ("sub-") tenant than the one this bot is deployed into
/// (see <see cref="AutoCert.Entra.EntraSubTenantOptions"/> and docs/setup/entra-id/installation.md), used to
/// both list AND rotate secrets/certificates on objects in that tenant. <see cref="Client"/> and
/// <see cref="Credential"/> are <see langword="null"/> when no sub-tenant is configured (or its
/// Key Vault secret hasn't been provisioned yet), in which case
/// <see cref="GraphEntraDirectoryService"/> refuses to act on any <c>IsSubTenant</c> target.
/// </summary>
public sealed class EntraSubTenantGraphClient(GraphServiceClient? client, TokenCredential? credential, string displayName)
{
    public GraphServiceClient? Client { get; } = client;

    /// <summary>
    /// The sub-tenant app's own <see cref="TokenCredential"/> — used to resolve its own Entra
    /// object id (the "owner" identity that must be added as <c>Owner</c> on objects in the
    /// sub-tenant), the same way the bot resolves its own object id in its home tenant.
    /// </summary>
    public TokenCredential? Credential { get; } = credential;

    /// <summary>Friendly label shown in the web UI's "Tenant" column. Never null/empty.</summary>
    public string DisplayName { get; } = string.IsNullOrWhiteSpace(displayName) ? "Sub-tenant" : displayName;
}
