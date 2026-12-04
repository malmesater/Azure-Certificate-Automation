using System.Text.Json.Serialization;

namespace AutoCert.Entra;

/// <summary>The kind of credential a rotation manages on an Entra application/service principal.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EntraCredentialType
{
    /// <summary>A client secret (<c>passwordCredential</c>) — added/removed via <c>addPassword</c>/<c>removePassword</c>.</summary>
    Secret,

    /// <summary>
    /// A certificate (<c>keyCredential</c>) — a Key Vault certificate's public bytes are attached via a
    /// direct PATCH of the <c>keyCredentials</c> collection (see <see cref="EntraCredentialTarget.CertificateName"/>),
    /// not Graph's <c>addKey</c>/<c>removeKey</c> service actions, which require a proof-of-possession
    /// token the bot can never hold.
    /// </summary>
    Certificate,

    /// <summary>
    /// The Microsoft Entra application proxy "verified custom domain" TLS certificate
    /// (<c>onPremisesPublishing.verifiedCustomDomainKeyCredential</c>/<c>verifiedCustomDomainPasswordCredential</c>)
    /// — a completely different concept from <see cref="Certificate"/>'s <c>keyCredentials</c>
    /// entry. It's the certificate Microsoft's edge presents for the app's custom external URL,
    /// not a client-authentication credential, and only applies to App Registrations published
    /// via App Proxy with a custom domain configured (see <see cref="EntraCredentialTarget.CertificateName"/>
    /// and docs/setup/entra-id/installation.md). Only exists on Graph's <c>beta</c> endpoint. Unlike <see cref="Certificate"/>,
    /// there's only ever one slot — Graph replaces it atomically, so rotation never has a
    /// pending-removal/grace-period phase.
    /// </summary>
    AppProxyCertificate
}
