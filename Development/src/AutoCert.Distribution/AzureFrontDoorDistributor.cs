using Azure.ResourceManager;
using Azure.ResourceManager.Cdn;
using Azure.ResourceManager.Cdn.Models;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCert.Distribution;

/// <summary>
/// Pushes a renewed certificate to an Azure Front Door (Standard/Premium) profile's custom
/// domains. Handles <see cref="WellKnownTargetTypes.AzureFrontDoor"/> targets.
/// </summary>
/// <remarks>
/// <para>
/// For any of the certificate's (non-wildcard) DNS names that aren't already a custom domain
/// on the profile, this distributor tries to auto-bind them itself via
/// <see cref="IHostNameDnsProvisioner"/> — creating a CNAME plus the <c>_dnsauth.</c>
/// domain-verification TXT record Front Door expects in whichever DNS zone the bot has
/// access to — before falling back to a <see cref="DistributionResult.Failure"/> asking for a
/// manual bind. Wildcard DNS names and zone-apex/root domains are never auto-bound and always
/// require a manual bind, same as <see cref="AzureAppServiceDistributor"/>.
/// </para>
/// <para>
/// Unlike App Service, a validated custom domain must also be explicitly associated with a
/// route before traffic serves through it — the target's <see cref="DistributionTarget.Parameters"/>
/// must carry <c>endpointName</c> and <c>routeName</c> identifying which one.
/// </para>
/// </remarks>
public sealed partial class AzureFrontDoorDistributor(
    ArmClient armClient,
    IOptions<AzureDistributorOptions> options,
    IHostNameDnsProvisioner dnsProvisioner,
    ILogger<AzureFrontDoorDistributor> logger) : ICertificateDistributor
{
    private const int DomainValidationPollAttempts = 12;
    private static readonly TimeSpan s_domainValidationPollDelay = TimeSpan.FromSeconds(10);

    /// <inheritdoc />
    public bool CanHandle(DistributionTarget target)
        => target is not null
           && string.Equals(target.TargetType, WellKnownTargetTypes.AzureFrontDoor, StringComparison.OrdinalIgnoreCase)
           && !string.IsNullOrWhiteSpace(target.ResourceGroup)
           && !string.IsNullOrWhiteSpace(target.ResourceName)
           && target.Parameters.ContainsKey("endpointName")
           && target.Parameters.ContainsKey("routeName");

    /// <summary>Azure resource names can't contain dots — Front Door custom domain resources are named after the hostname with dots replaced.</summary>
    internal static string ToCustomDomainResourceName(string hostName) => hostName.Replace('.', '-');

    /// <summary>Whether a custom domain's TLS settings already reference the given secret at the expected thumbprint.</summary>
    private static bool IsUpToDate(FrontDoorCustomDomainResource domain, FrontDoorSecretResource secret, string expectedThumbprint)
    {
        if (domain.Data.TlsSettings is not { } https || https.SecretId != secret.Id)
        {
            return false;
        }

        return secret.Data.Properties is CustomerCertificateProperties { Thumbprint: { } thumbprint }
               && string.Equals(thumbprint, expectedThumbprint, StringComparison.OrdinalIgnoreCase);
    }

    [LoggerMessage(LogLevel.Warning, "No custom domains on Front Door profile '{ProfileName}' match any of the certificate's DNS names. TargetId: {TargetId}. CertificateDnsNames: {CertificateDnsNames}. ExistingHostNames: {ExistingHostNames}")]
    private static partial void LogNoMatchingCustomDomains(ILogger logger, string targetId, string profileName, string certificateDnsNames, string existingHostNames);

    [LoggerMessage(LogLevel.Information, "Automatic custom-domain binding skipped for '{DnsName}'. TargetId: {TargetId}. Reason: {Reason}")]
    private static partial void LogAutoBindSkipped(ILogger logger, string targetId, string dnsName, string reason);

    [LoggerMessage(LogLevel.Warning, "Front Door domain validation did not converge for '{DnsName}'. TargetId: {TargetId}. State: {State}")]
    private static partial void LogDomainValidationDidNotConverge(ILogger logger, string targetId, string dnsName, string state);

    [LoggerMessage(LogLevel.Information, "Certificate distributed to Azure Front Door. TargetId: {TargetId}. CustomDomainsUpdated: {CustomDomainsUpdated}")]
    private static partial void LogDistributed(ILogger logger, string targetId, int customDomainsUpdated);
}
