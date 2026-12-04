using System.Text.Json;

using Azure.ResourceManager;
using Azure.ResourceManager.Network.Models;
using Azure.Security.KeyVault.Secrets;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCert.Distribution;

/// <summary>
/// Pushes a renewed certificate to an Azure Application Gateway's SSL certificate. Handles
/// <see cref="WellKnownTargetTypes.AzureApplicationGateway"/> targets.
/// </summary>
/// <remarks>
/// <para>
/// Supports two certificate sources, selected via the target's <c>certificateSource</c>
/// parameter (default: <c>keyVaultReference</c>):
/// </para>
/// <para>
/// <b>keyVaultReference</b> (default) — unlike <see cref="AzureAppServiceDistributor"/>/
/// <see cref="AzureFrontDoorDistributor"/>, the certificate doesn't need to be re-imported on
/// every renewal: once an <see cref="ApplicationGatewaySslCertificate"/> references a Key Vault
/// secret by its versionless URI, the gateway auto-polls Key Vault and picks up new versions on
/// its own. This distributor's job is mainly to ensure that link exists, and to force an
/// immediate refresh (a PUT) rather than waiting for the gateway's own poll interval. Requires
/// the gateway to have a user-assigned managed identity with "Key Vault Secrets User" on the
/// certificate's Key Vault — Application Gateway cannot use the bot's own identity to read the
/// secret.
/// </para>
/// <para>
/// <b>pfx</b> — the bot itself reads the raw PFX bytes from Key Vault (it already holds
/// Key Vault Secrets/Certificates Officer on its own vault) and embeds them directly into the
/// SSL certificate's <c>data</c>/<c>password</c> fields via ARM. The gateway never talks to Key
/// Vault itself, so no gateway-side managed identity or Key Vault RBAC grant is needed — only
/// the bot's existing "Network Contributor" on the gateway. A fresh random password is
/// generated in memory for each upload; it isn't persisted anywhere since it's only needed to
/// unlock the PFX at import time.
/// </para>
/// </remarks>
public sealed partial class AzureApplicationGatewayDistributor(
    ArmClient armClient,
    SecretClient secretClient,
    IOptions<AzureDistributorOptions> options,
    ILogger<AzureApplicationGatewayDistributor> logger) : ICertificateDistributor
{
    private const string SslCertificateNameParameter = "sslCertificateName";
    private const string CertificateSourceParameter = "certificateSource";
    private const string KeyVaultReferenceCertificateSource = "keyVaultReference";
    private const string PfxCertificateSource = "pfx";

    /// <inheritdoc />
    public bool CanHandle(DistributionTarget target)
        => target is not null
           && string.Equals(target.TargetType, WellKnownTargetTypes.AzureApplicationGateway, StringComparison.OrdinalIgnoreCase)
           && !string.IsNullOrWhiteSpace(target.ResourceGroup)
           && !string.IsNullOrWhiteSpace(target.ResourceName)
           && target.Parameters.TryGetValue(SslCertificateNameParameter, out var sslCertificateName)
           && !string.IsNullOrWhiteSpace(sslCertificateName)
           && IsRecognizedCertificateSource(target);

    /// <summary>
    /// <c>certificateSource</c> is optional; a missing/blank value means <c>keyVaultReference</c>.
    /// Any value other than the two recognized ones fails closed (this distributor won't handle
    /// the target) rather than silently falling back to a default.
    /// </summary>
    private static bool IsRecognizedCertificateSource(DistributionTarget target)
        => !target.Parameters.TryGetValue(CertificateSourceParameter, out var certificateSource)
           || string.IsNullOrWhiteSpace(certificateSource)
           || string.Equals(certificateSource, KeyVaultReferenceCertificateSource, StringComparison.OrdinalIgnoreCase)
           || string.Equals(certificateSource, PfxCertificateSource, StringComparison.OrdinalIgnoreCase);

    private static bool IsPfxCertificateSource(DistributionTarget target)
        => target.Parameters.TryGetValue(CertificateSourceParameter, out var certificateSource)
           && string.Equals(certificateSource, PfxCertificateSource, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Decodes an <see cref="ApplicationGatewaySslCertificate.PublicCertData"/> value into the raw
    /// certificate bytes it represents. The SDK models this property (like <c>Data</c>) as a raw JSON
    /// payload rather than as base64-encoded bytes directly, so the underlying <see cref="BinaryData"/>
    /// holds a JSON-encoded base64 string (e.g. <c>"MIIC..."</c>) rather than the decoded bytes
    /// themselves — this must be JSON-deserialized to a string first, then base64-decoded.
    /// </summary>
    private static byte[]? TryDecodePublicCertData(BinaryData publicCertData)
    {
        try
        {
            var base64 = publicCertData.ToObjectFromJson<string>();
            return base64 is null ? null : Convert.FromBase64String(base64);
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    [LoggerMessage(LogLevel.Warning, "Failed to fetch Application Gateway '{GatewayName}'. TargetId: {TargetId}. Reason: {Reason}")]
    private static partial void LogGatewayFetchFailed(ILogger logger, string targetId, string gatewayName, string reason);

    [LoggerMessage(LogLevel.Warning, "Failed to read PFX certificate '{CertificateName}' from Key Vault. TargetId: {TargetId}. Reason: {Reason}")]
    private static partial void LogPfxFetchFailed(ILogger logger, string targetId, string certificateName, string reason);

    [LoggerMessage(LogLevel.Warning, "No HTTP listener on Application Gateway '{GatewayName}' referencing SSL certificate '{SslCertificateName}' matches any of the certificate's DNS names. TargetId: {TargetId}. CertificateDnsNames: {CertificateDnsNames}")]
    private static partial void LogNoMatchingListener(ILogger logger, string targetId, string gatewayName, string sslCertificateName, string certificateDnsNames);

    [LoggerMessage(LogLevel.Information, "Certificate distributed to Azure Application Gateway. TargetId: {TargetId}. GatewayName: {GatewayName}. SslCertificateName: {SslCertificateName}")]
    private static partial void LogDistributed(ILogger logger, string targetId, string gatewayName, string sslCertificateName);
}
