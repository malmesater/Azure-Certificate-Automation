
using Azure.ResourceManager;
using Azure.ResourceManager.AppContainers;
using Azure.Security.KeyVault.Secrets;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCert.Distribution;

/// <summary>
/// Pushes a renewed certificate to an Azure Container Apps custom domain. Handles
/// <see cref="WellKnownTargetTypes.AzureContainerApps"/> targets.
/// </summary>
/// <remarks>
/// <para>
/// Unlike every other target this project distributes to, a Container Apps custom domain
/// certificate spans <b>two</b> ARM resources: the certificate itself is a child of the
/// <b>Managed Environment</b> (<c>Microsoft.App/managedEnvironments/certificates</c>, identified
/// by this target's <c>environmentName</c>/<c>environmentResourceGroup</c> parameters), while the
/// custom domain binding that references it lives on <see cref="DistributionTarget.ResourceName"/>
/// itself — the <b>Container App</b>'s own <c>configuration.ingress.customDomains</c> list. Both
/// steps are required on every first bind; only the environment certificate step repeats on a
/// routine rotation (see below).
/// </para>
/// <para>
/// For any of the certificate's (non-wildcard) DNS names that aren't already a custom domain on
/// the app, this distributor tries to auto-bind them itself via <see cref="IHostNameDnsProvisioner"/>
/// — creating the CNAME + <c>asuid.</c> verification TXT record in whichever DNS zone the bot has
/// access to (the exact same convention <see cref="AzureAppServiceDistributor"/> uses, since
/// Container Apps' domain-ownership check is the same <c>asuid.&lt;hostName&gt;</c> TXT record
/// against <see cref="ContainerAppData.CustomDomainVerificationId"/>) — before falling back to a
/// <see cref="DistributionResult.Failure"/> asking for a manual bind. Wildcard DNS names and
/// zone-apex/root domains are never auto-bound, same as every other auto-bind distributor here.
/// </para>
/// <para>
/// The target's <c>certificateSource</c> parameter selects how the environment certificate itself
/// is populated (default: <c>keyVaultReference</c>):
/// </para>
/// <para>
/// <b>keyVaultReference</b> (default, recommended) — the environment certificate resource
/// references the certificate by its <i>versionless</i> Key Vault secret URI plus an identity
/// (<c>identity</c> parameter: a user-assigned identity's full resource ID, or the literal string
/// <c>"System"</c> for the environment's system-assigned identity — Container Apps' own
/// convention, unlike <see cref="AzureApiManagementDistributor"/>'s bare client-ID form). Once that
/// link exists, Azure keeps the certificate in sync with new Key Vault secret versions on its own —
/// this distributor's job on a routine rotation is therefore to do nothing at the certificate level
/// (no ARM write) as long as the link hasn't drifted, mirroring
/// <see cref="AzureApiManagementDistributor"/> and <see cref="AzureApplicationGatewayDistributor"/>.
/// Requires the environment to have a system- or user-assigned managed identity granted
/// "Key Vault Secrets User" on the certificate's Key Vault.
/// </para>
/// <para>
/// <b>pfx</b> — the bot reads the raw PFX bytes from its own Key Vault and embeds them directly
/// into the environment certificate resource, same trade-off as
/// <see cref="AzureApplicationGatewayDistributor"/>'s/<see cref="AzureApiManagementDistributor"/>'s
/// pfx source (no environment-side identity or Key Vault RBAC needed, but a fresh upload — and a
/// full certificate-resource write — on every single rotation instead of just the first bind).
/// </para>
/// </remarks>
public sealed partial class AzureContainerAppsDistributor(
    ArmClient armClient,
    SecretClient secretClient,
    IOptions<AzureDistributorOptions> options,
    IHostNameDnsProvisioner dnsProvisioner,
    ILogger<AzureContainerAppsDistributor> logger) : ICertificateDistributor
{
    private const string EnvironmentNameParameter = "environmentName";

    /// <summary>Optional override when the Managed Environment lives in a different resource group than the Container App itself; defaults to the target's own <see cref="DistributionTarget.ResourceGroup"/>.</summary>
    private const string EnvironmentResourceGroupParameter = "environmentResourceGroup";

    private const string CertificateSourceParameter = "certificateSource";
    private const string IdentityParameter = "identity";
    private const string KeyVaultReferenceCertificateSource = "keyVaultReference";
    private const string PfxCertificateSource = "pfx";

    /// <summary>Container Apps' own sentinel value for "use the environment's system-assigned identity" — unlike API Management, there is no null/absent convention.</summary>
    private const string SystemAssignedIdentityValue = "System";

    /// <inheritdoc />
    public bool CanHandle(DistributionTarget target)
        => target is not null
           && string.Equals(target.TargetType, WellKnownTargetTypes.AzureContainerApps, StringComparison.OrdinalIgnoreCase)
           && !string.IsNullOrWhiteSpace(target.ResourceGroup)
           && !string.IsNullOrWhiteSpace(target.ResourceName)
           && target.Parameters.TryGetValue(EnvironmentNameParameter, out var environmentName)
           && !string.IsNullOrWhiteSpace(environmentName)
           && IsRecognizedCertificateSource(target);

    /// <summary><c>certificateSource</c> is optional; a missing/blank value means <c>keyVaultReference</c>.</summary>
    private static bool IsRecognizedCertificateSource(DistributionTarget target)
        => !target.Parameters.TryGetValue(CertificateSourceParameter, out var certificateSource)
           || string.IsNullOrWhiteSpace(certificateSource)
           || string.Equals(certificateSource, KeyVaultReferenceCertificateSource, StringComparison.OrdinalIgnoreCase)
           || string.Equals(certificateSource, PfxCertificateSource, StringComparison.OrdinalIgnoreCase);

    private static bool IsPfxCertificateSource(DistributionTarget target)
        => target.Parameters.TryGetValue(CertificateSourceParameter, out var certificateSource)
           && string.Equals(certificateSource, PfxCertificateSource, StringComparison.OrdinalIgnoreCase);

    private static string ResolveIdentity(DistributionTarget target)
        => target.Parameters.TryGetValue(IdentityParameter, out var identity) && !string.IsNullOrWhiteSpace(identity)
            ? identity
            : SystemAssignedIdentityValue;

    private static string ResolveEnvironmentResourceGroup(DistributionTarget target)
        => target.Parameters.TryGetValue(EnvironmentResourceGroupParameter, out var environmentResourceGroup) && !string.IsNullOrWhiteSpace(environmentResourceGroup)
            ? environmentResourceGroup
            : target.ResourceGroup;

    [LoggerMessage(LogLevel.Warning, "Failed to fetch Container App '{AppName}'. TargetId: {TargetId}. Reason: {Reason}")]
    private static partial void LogAppFetchFailed(ILogger logger, string targetId, string appName, string reason);

    [LoggerMessage(LogLevel.Warning, "Failed to fetch Managed Environment '{EnvironmentName}'. TargetId: {TargetId}. Reason: {Reason}")]
    private static partial void LogEnvironmentFetchFailed(ILogger logger, string targetId, string environmentName, string reason);

    [LoggerMessage(LogLevel.Warning, "No custom domains on Container App '{AppName}' match any of the certificate's DNS names. TargetId: {TargetId}. CertificateDnsNames: {CertificateDnsNames}. ExistingHostNames: {ExistingHostNames}")]
    private static partial void LogNoMatchingCustomDomains(ILogger logger, string targetId, string appName, string certificateDnsNames, string existingHostNames);

    [LoggerMessage(LogLevel.Information, "Automatic custom-domain binding skipped for '{DnsName}'. TargetId: {TargetId}. Reason: {Reason}")]
    private static partial void LogAutoBindSkipped(ILogger logger, string targetId, string dnsName, string reason);

    [LoggerMessage(LogLevel.Warning, "Failed to read PFX certificate '{CertificateName}' from Key Vault. TargetId: {TargetId}. Reason: {Reason}")]
    private static partial void LogPfxFetchFailed(ILogger logger, string targetId, string certificateName, string reason);

    [LoggerMessage(LogLevel.Information, "Certificate distributed to Azure Container Apps. TargetId: {TargetId}. AppName: {AppName}. CustomDomainsUpdated: {CustomDomainsUpdated}")]
    private static partial void LogDistributed(ILogger logger, string targetId, string appName, int customDomainsUpdated);
}
