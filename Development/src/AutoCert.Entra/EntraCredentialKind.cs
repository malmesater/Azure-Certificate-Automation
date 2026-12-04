using System.Text.Json.Serialization;

namespace AutoCert.Entra;

/// <summary>
/// Discriminates whether an <see cref="EntraCredentialTarget"/> points at an application
/// (App Registration) object or a service principal (Enterprise Application) object.
/// </summary>
/// <remarks>
/// An application and its auto-generated service principal share the same <c>appId</c>
/// (client id) but have <b>different</b> object ids and different Graph endpoints for
/// credential management (<c>/applications/{id}</c> vs. <c>/servicePrincipals/{id}</c>).
/// A registration you own always shows up as <see cref="AppRegistration"/> — a
/// <see cref="EnterpriseApplication"/> registration is only ever used for service principals
/// that have no local <c>application</c> object in this tenant (multi-tenant apps other
/// organizations shared in, first-party Microsoft apps, legacy service principals, etc.).
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EntraCredentialKind
{
    /// <summary>An <c>application</c> object this tenant owns — managed via <c>/applications/{id}</c>.</summary>
    AppRegistration,

    /// <summary>A <c>servicePrincipal</c> object with no local application — managed via <c>/servicePrincipals/{id}</c>.</summary>
    EnterpriseApplication
}
