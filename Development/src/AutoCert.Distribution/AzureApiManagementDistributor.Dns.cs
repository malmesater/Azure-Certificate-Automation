using Azure.ResourceManager.ApiManagement;
using Azure.ResourceManager.ApiManagement.Models;

using Microsoft.Extensions.Logging;

namespace AutoCert.Distribution;

public sealed partial class AzureApiManagementDistributor
{
    /// <summary>
    /// Creates the CNAME API Management's ownership check looks for — <paramref name="hostName"/>
    /// pointing at the service's own default hostname for that endpoint — when the hostname's zone
    /// is one the bot manages. Best effort, like the App Service and Container Apps auto-bind: when
    /// it can't (no matching zone, a zone apex, a wildcard, or no capable DNS provider), the
    /// PATCH that follows fails with API Management's own CustomHostnameOwnershipCheckFailed,
    /// which already names the exact record to create by hand.
    /// </summary>
    private async Task TryProvisionHostnameCnameAsync(
        DistributionTarget target,
        string hostName,
        HostnameType hostnameType,
        ApiManagementServiceData serviceData,
        List<DistributionStep> steps,
        CancellationToken cancellationToken)
    {
        if (hostName.StartsWith("*.", StringComparison.Ordinal))
        {
            // A wildcard can't be the owner of a CNAME; API Management validates those another way.
            return;
        }

        var defaultHost = ResolveDefaultHostName(serviceData, hostnameType);

        if (defaultHost is null)
        {
            LogAutoBindSkipped(logger, target.Id, hostName, $"API Management doesn't report a default hostname for the {hostnameType} endpoint.");
            return;
        }

        TimeSpan propagationDelay;

        try
        {
            propagationDelay = await dnsProvisioner
                .ProvisionAsync(hostName, [new DnsRecordSpec("", DnsRecordKind.Cname, defaultHost)], cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            LogAutoBindSkipped(logger, target.Id, hostName, ex.Message);
            return;
        }

        // API Management resolves the CNAME itself during the PATCH, so give it time to propagate.
        await Task.Delay(propagationDelay, cancellationToken).ConfigureAwait(false);

        steps.Add(new DistributionStep(
            $"auto-bind-{hostName}",
            DistributionOutcome.Succeeded,
            $"Created CNAME '{hostName}' → '{defaultHost}' via automatic DNS provisioning."));
    }

    /// <summary>
    /// The service's own *.azure-api.net hostname a custom hostname of <paramref name="hostnameType"/>
    /// must CNAME to. Null for an endpoint the service doesn't expose (e.g. no developer portal on
    /// the Consumption tier) or one it reports no URL for (the self-hosted gateway configuration API).
    /// </summary>
    internal static string? ResolveDefaultHostName(ApiManagementServiceData serviceData, HostnameType hostnameType)
    {
        var uri = hostnameType switch
        {
            _ when hostnameType == HostnameType.Proxy => serviceData.GatewayUri,
            _ when hostnameType == HostnameType.Portal => serviceData.PortalUri,
            _ when hostnameType == HostnameType.Management => serviceData.ManagementApiUri,
            _ when hostnameType == HostnameType.Scm => serviceData.ScmUri,
            _ when hostnameType == HostnameType.DeveloperPortal => serviceData.DeveloperPortalUri,
            _ => null,
        };

        return uri?.Host;
    }

    [LoggerMessage(LogLevel.Information, "Automatic DNS binding skipped for API Management hostname '{HostName}'. TargetId: {TargetId}. Reason: {Reason}")]
    private static partial void LogAutoBindSkipped(ILogger logger, string targetId, string hostName, string reason);
}
