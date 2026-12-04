using System.Text.Json.Serialization;

namespace AutoCert.Entra;

/// <summary>
/// Categorizes a <see cref="EntraEnterpriseApplicationSummary"/> the same way the Entra ID portal's
/// "Enterprise applications" blade does, so the Enterprise Applications page can offer the same
/// "Application type" filter (Enterprise Applications / Microsoft Applications / Managed Identities).
/// Derived from Graph's <c>servicePrincipalType</c> and <c>appOwnerOrganizationId</c> — see
/// <c>GraphEntraDirectoryService.ToApplicationType</c>. Not applicable to <see cref="EntraAppRegistrationSummary"/>
/// (application objects this tenant owns are never Microsoft-owned or managed identities).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EntraApplicationType
{
    /// <summary>
    /// A regular service principal not owned by Microsoft's own tenant — the common case for
    /// third-party and multi-tenant applications.
    /// </summary>
    EnterpriseApplication,

    /// <summary>
    /// A service principal whose <c>appOwnerOrganizationId</c> is Microsoft's own home tenant —
    /// first-party Microsoft applications (e.g. "Office 365 Exchange Online", "Microsoft Graph").
    /// </summary>
    MicrosoftApplication,

    /// <summary>A service principal with <c>servicePrincipalType == "ManagedIdentity"</c>.</summary>
    ManagedIdentity
}
