
using Azure;
using Azure.ResourceManager;
using Azure.ResourceManager.ApiManagement;
using Azure.ResourceManager.ApiManagement.Models;
using Azure.Security.KeyVault.Secrets;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCert.Distribution;

/// <summary>
/// Pushes a renewed certificate to an Azure API Management custom domain. Handles
/// <see cref="WellKnownTargetTypes.AzureApiManagement"/> targets.
/// </summary>
/// <remarks>
/// <para>
/// Applying a <c>hostnameConfigurations</c> change is a service-level infrastructure operation
/// on API Management — Microsoft's own docs warn it "can take 15 minutes or longer" (observed up
/// to ~80 minutes in practice) and that no other infrastructure change (scaling, VNet
/// configuration, etc.) can be made on the service while it's in progress. Both certificate
/// sources below therefore avoid issuing that PATCH except when it's actually needed:
/// </para>
/// <para>
/// <b>keyVaultReference</b> (default, recommended) — like
/// <see cref="AzureApplicationGatewayDistributor"/>'s equivalent mode, the hostname configuration
/// references the certificate by a <i>versionless</i> Key Vault secret URI. Once that link
/// exists, API Management syncs new certificate versions on its own — per Microsoft's docs, this
/// can take up to 1-2 days but requires no ARM operation and does not trigger the infrastructure
/// lockout above. Since renewal runs ~30 days before expiry, that lag is not a concern. This
/// distributor's job on a routine rotation is therefore to do <i>nothing</i>: it only PATCHes the
/// service when the hostname configuration doesn't exist yet or has actually drifted (first bind,
/// or the identity/binding parameters changed) — never just because the underlying secret got a
/// new version.
/// </para>
/// <para>
/// <b>pfx</b> — the bot reads the raw PFX bytes from its own Key Vault and embeds them directly
/// via ARM, same trade-off as the Application Gateway distributor's pfx source (no target-side
/// identity/Key Vault RBAC needed). Unlike Application Gateway, API Management has no separate
/// certificate sub-resource to update independently — the bytes live inline on
/// <c>hostnameConfigurations</c> — so this source pays the full infrastructure-lockout PATCH on
/// <i>every single rotation</i>, not just the first bind. Prefer keyVaultReference unless the
/// target genuinely cannot grant API Management an identity with Key Vault access.
/// </para>
/// <para>
/// When a PATCH is actually needed, <c>DistributeAsync</c> starts it with
/// <see cref="WaitUntil.Started"/> rather than blocking for the full ~80 minutes: if it hasn't
/// finished by the time the call returns, this returns <see cref="DistributionOutcome.InProgress"/>
/// with the service's own ARM resource ID as <see cref="DistributionResult.ResumeToken"/>.
/// <see cref="CheckStatusAsync"/> re-fetches the service by that ID and inspects
/// <see cref="ApiManagementServiceData.ProvisioningState"/> directly to resume polling — called by
/// <c>DistributionActivities.CheckDistributionStatus</c> from a durable-timer loop at the
/// orchestrator level, so no worker or Activity-function execution slot is held between checks.
/// This deliberately avoids <c>Operation.GetRehydrationToken()</c>: observed live, it returns
/// <see langword="null"/> for this particular update operation (API Management's PATCH LRO is
/// resource-state-based rather than the <c>Location</c>/<c>Azure-AsyncOperation</c> header pattern
/// the SDK can capture into a rehydration token), which crashed the first attempt at this fix with
/// "did not return a rehydration token to resume polling with" instead of ever reaching the waiting
/// state. Polling <c>ProvisioningState</c> on the resource itself needs no SDK-side LRO metadata at
/// all — just the resource ID, which the target's own parameters already provide.
/// </para>
/// </remarks>
public sealed partial class AzureApiManagementDistributor(
    ArmClient armClient,
    SecretClient secretClient,
    IHostNameDnsProvisioner dnsProvisioner,
    IOptions<AzureDistributorOptions> options,
    ILogger<AzureApiManagementDistributor> logger) : ICertificateDistributor
{
    private const string HostNameParameter = "hostName";
    private const string HostnameTypeParameter = "hostnameType";
    private const string CertificateSourceParameter = "certificateSource";
    private const string IdentityClientIdParameter = "identityClientId";
    private const string DefaultSslBindingParameter = "defaultSslBinding";
    private const string NegotiateClientCertificateParameter = "negotiateClientCertificate";

    private const string KeyVaultReferenceCertificateSource = "keyVaultReference";
    private const string PfxCertificateSource = "pfx";

    private static readonly IReadOnlyDictionary<string, HostnameType> s_hostnameTypesByName = new Dictionary<string, HostnameType>(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(HostnameType.Proxy)] = HostnameType.Proxy,
        [nameof(HostnameType.Portal)] = HostnameType.Portal,
        [nameof(HostnameType.Management)] = HostnameType.Management,
        [nameof(HostnameType.Scm)] = HostnameType.Scm,
        [nameof(HostnameType.DeveloperPortal)] = HostnameType.DeveloperPortal,
        [nameof(HostnameType.ConfigurationApi)] = HostnameType.ConfigurationApi
    };

    /// <inheritdoc />
    public bool CanHandle(DistributionTarget target)
        => target is not null
           && string.Equals(target.TargetType, WellKnownTargetTypes.AzureApiManagement, StringComparison.OrdinalIgnoreCase)
           && !string.IsNullOrWhiteSpace(target.ResourceGroup)
           && !string.IsNullOrWhiteSpace(target.ResourceName)
           && target.Parameters.TryGetValue(HostNameParameter, out var hostName)
           && !string.IsNullOrWhiteSpace(hostName)
           && IsRecognizedHostnameType(target)
           && IsRecognizedCertificateSource(target);

    /// <summary><c>hostnameType</c> is optional; a missing/blank value means <see cref="HostnameType.Proxy"/> (the Gateway endpoint).</summary>
    private static bool IsRecognizedHostnameType(DistributionTarget target)
        => !target.Parameters.TryGetValue(HostnameTypeParameter, out var hostnameType)
           || string.IsNullOrWhiteSpace(hostnameType)
           || s_hostnameTypesByName.ContainsKey(hostnameType);

    private static HostnameType ResolveHostnameType(DistributionTarget target)
        => target.Parameters.TryGetValue(HostnameTypeParameter, out var hostnameType) && s_hostnameTypesByName.TryGetValue(hostnameType, out var resolved)
            ? resolved
            : HostnameType.Proxy;

    /// <summary><c>certificateSource</c> is optional; a missing/blank value means <c>keyVaultReference</c>.</summary>
    private static bool IsRecognizedCertificateSource(DistributionTarget target)
        => !target.Parameters.TryGetValue(CertificateSourceParameter, out var certificateSource)
           || string.IsNullOrWhiteSpace(certificateSource)
           || string.Equals(certificateSource, KeyVaultReferenceCertificateSource, StringComparison.OrdinalIgnoreCase)
           || string.Equals(certificateSource, PfxCertificateSource, StringComparison.OrdinalIgnoreCase);

    private static bool IsPfxCertificateSource(DistributionTarget target)
        => target.Parameters.TryGetValue(CertificateSourceParameter, out var certificateSource)
           && string.Equals(certificateSource, PfxCertificateSource, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The <c>identityClientId</c> ARM property is only meaningful for a <i>user-assigned</i>
    /// identity — it must hold that identity's actual Azure AD client ID (a GUID). To use the
    /// service's system-assigned identity instead, the property must be left <see langword="null"/>;
    /// there is no sentinel string for it (a literal like <c>"SystemAssigned"</c> is rejected by
    /// ARM with <c>InvalidManagedServiceIdentityClientId</c>, since it isn't a valid GUID).
    /// </summary>
    private static string? ResolveIdentityClientId(DistributionTarget target)
        => target.Parameters.TryGetValue(IdentityClientIdParameter, out var identityClientId) && !string.IsNullOrWhiteSpace(identityClientId)
            ? identityClientId
            : null;

    private static bool ResolveBoolParameter(DistributionTarget target, string parameterName)
        => target.Parameters.TryGetValue(parameterName, out var value) && bool.TryParse(value, out var parsed) && parsed;


    [LoggerMessage(LogLevel.Warning, "Failed to fetch API Management service '{ServiceName}'. TargetId: {TargetId}. Reason: {Reason}")]
    private static partial void LogServiceFetchFailed(ILogger logger, string targetId, string serviceName, string reason);

    [LoggerMessage(LogLevel.Warning, "Failed to read PFX certificate '{CertificateName}' from Key Vault. TargetId: {TargetId}. Reason: {Reason}")]
    private static partial void LogPfxFetchFailed(ILogger logger, string targetId, string certificateName, string reason);

    [LoggerMessage(LogLevel.Information, "Certificate distributed to Azure API Management. TargetId: {TargetId}. ServiceName: {ServiceName}. HostName: {HostName}")]
    private static partial void LogDistributed(ILogger logger, string targetId, string serviceName, string hostName);

    [LoggerMessage(LogLevel.Information, "API Management hostname configuration update started and is still in progress. TargetId: {TargetId}. ServiceName: {ServiceName}. HostName: {HostName}")]
    private static partial void LogDistributionInProgress(ILogger logger, string targetId, string serviceName, string hostName);

    [LoggerMessage(LogLevel.Warning, "API Management hostname configuration update failed. TargetId: {TargetId}. ServiceName: {ServiceName}. Reason: {Reason}")]
    private static partial void LogServiceUpdateFailed(ILogger logger, string targetId, string serviceName, string reason);
}
