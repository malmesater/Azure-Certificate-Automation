using Azure.Core;
using Azure.ResourceManager;
using Azure.ResourceManager.AppService;
using Azure.ResourceManager.AppService.Models;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCert.Distribution;

/// <summary>
/// Pushes a renewed certificate to an Azure App Service site's SSL bindings. Handles
/// <see cref="WellKnownTargetTypes.AzureAppService"/> targets.
/// </summary>
/// <remarks>
/// <para>
/// For any of the certificate's (non-wildcard) DNS names that aren't already bound to the site,
/// this distributor tries to auto-bind them itself via <see cref="IHostNameDnsProvisioner"/> —
/// creating the CNAME + <c>asuid.</c> verification TXT record in whichever DNS zone the bot has
/// access to, then the hostname binding itself — before falling back to a
/// <see cref="DistributionResult.Failure"/> asking for a manual bind. Wildcard DNS names and
/// zone-apex/root domains are never auto-bound (a wildcard can't become a single hostname
/// binding; an apex can't be CNAME'd to an App Service site) and always require a manual bind.
/// </para>
/// <para>
/// SNI SSL bindings require the target App Service Plan to be Basic tier or higher; Free/Shared
/// plans fail the binding update with an Azure-side error, surfaced as-is via
/// <see cref="DistributionResult.Failure"/> rather than pre-checked here.
/// </para>
/// </remarks>
public sealed partial class AzureAppServiceDistributor(
    ArmClient armClient,
    IOptions<AzureDistributorOptions> options,
    IHostNameDnsProvisioner dnsProvisioner,
    ILogger<AzureAppServiceDistributor> logger) : ICertificateDistributor
{
    private const int CertificateImportPollAttempts = 6;
    private static readonly TimeSpan s_certificateImportPollDelay = TimeSpan.FromSeconds(5);

    /// <inheritdoc />
    public bool CanHandle(DistributionTarget target)
        => target is not null
           && string.Equals(target.TargetType, WellKnownTargetTypes.AzureAppService, StringComparison.OrdinalIgnoreCase)
           && !string.IsNullOrWhiteSpace(target.ResourceGroup)
           && !string.IsNullOrWhiteSpace(target.ResourceName);

    /// <inheritdoc />
    /// <summary>
    /// Intersects the certificate's DNS names against the site's existing hostname bindings.
    /// Supports exact matches and single-label wildcard matches (a certificate DNS name of
    /// <c>*.example.com</c> matches a binding of <c>foo.example.com</c> but not
    /// <c>a.b.example.com</c> or <c>example.com</c> itself), consistent with standard X.509
    /// wildcard semantics.
    /// </summary>
    internal static IReadOnlyList<string> IntersectHostNames(IReadOnlyList<string> certificateDnsNames, IEnumerable<string> siteHostNames)
    {
        var matches = new List<string>();

        foreach (var hostName in siteHostNames)
        {
            if (string.IsNullOrWhiteSpace(hostName))
            {
                continue;
            }

            var normalized = hostName.Trim();

            if (matches.Contains(normalized, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            if (certificateDnsNames.Any(dns => MatchesDnsName(normalized, dns)))
            {
                matches.Add(normalized);
            }
        }

        return matches;
    }

    /// <summary>
    /// Resolves the subscription a target lives in: the target's own <c>SubscriptionId</c> when
    /// set, otherwise the bot's own subscription (parsed from <paramref name="selfResourceId"/>).
    /// </summary>
    internal static string ResolveSubscriptionId(string? targetSubscriptionId, string selfResourceId)
        => string.IsNullOrWhiteSpace(targetSubscriptionId)
            ? new ResourceIdentifier(selfResourceId).SubscriptionId ?? string.Empty
            : targetSubscriptionId;

    /// <summary>Whether a hostname binding already references the given thumbprint with SNI SSL enabled.</summary>
    internal static bool IsUpToDate(HostNameBindingData bindingData, string expectedThumbprint)
        => bindingData.SslState == HostNameBindingSslState.SniEnabled
           && string.Equals(bindingData.ThumbprintString, expectedThumbprint, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesDnsName(string hostName, string certificateDnsName)
    {
        if (string.Equals(hostName, certificateDnsName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!certificateDnsName.StartsWith("*.", StringComparison.Ordinal))
        {
            return false;
        }

        var suffix = certificateDnsName[1..]; // "*.example.com" -> ".example.com"

        return hostName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
               && hostName.Length > suffix.Length
               && !hostName[..^suffix.Length].Contains('.'); // wildcard matches exactly one label
    }

    [LoggerMessage(LogLevel.Warning, "No hostname bindings on site '{SiteName}' match any of the certificate's DNS names. TargetId: {TargetId}. CertificateDnsNames: {CertificateDnsNames}. ExistingHostNames: {ExistingHostNames}")]
    private static partial void LogNoMatchingHostNames(ILogger logger, string targetId, string siteName, string certificateDnsNames, string existingHostNames);

    [LoggerMessage(LogLevel.Information, "Automatic custom-domain binding skipped for '{DnsName}'. TargetId: {TargetId}. Reason: {Reason}")]
    private static partial void LogAutoBindSkipped(ILogger logger, string targetId, string dnsName, string reason);

    [LoggerMessage(LogLevel.Warning, "Certificate import did not converge to the expected thumbprint. TargetId: {TargetId}. Expected: {Expected}. Found: {Found}")]
    private static partial void LogImportDidNotConverge(ILogger logger, string targetId, string expected, string found);

    [LoggerMessage(LogLevel.Information, "Certificate distributed to Azure App Service. TargetId: {TargetId}. HostNamesUpdated: {HostNamesUpdated}")]
    private static partial void LogDistributed(ILogger logger, string targetId, int hostNamesUpdated);
}
