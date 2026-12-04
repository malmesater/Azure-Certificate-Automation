using AutoCert.App.Extensions;
using AutoCert.App.Providers;
using AutoCert.Distribution;

namespace AutoCert.App.Services;

/// <summary>
/// Implements <see cref="IHostNameDnsProvisioner"/> (defined in the Distribution project) on top
/// of the bot's own <see cref="IDnsProvider"/> instances, so <c>AzureAppServiceDistributor</c> can
/// auto-bind a certificate's DNS name as an App Service custom domain without the Distribution
/// project referencing the App project.
/// </summary>
public sealed class AzureHostNameDnsProvisioner(IEnumerable<IDnsProvider> dnsProviders) : IHostNameDnsProvisioner
{
    public async Task<TimeSpan> ProvisionAsync(string hostName, IReadOnlyList<DnsRecordSpec> records, CancellationToken cancellationToken = default)
    {
        var (matchedZone, relativeRecordName) = await FindBindableZoneAsync(hostName, cancellationToken).ConfigureAwait(false);

        foreach (var record in records)
        {
            var recordName = $"{record.NamePrefix}{relativeRecordName}";

            switch (record.Kind)
            {
                case DnsRecordKind.Cname:
                    await matchedZone.DnsProvider.CreateCnameRecordAsync(matchedZone, recordName, record.Value, cancellationToken).ConfigureAwait(false);
                    break;
                case DnsRecordKind.Txt:
                    await matchedZone.DnsProvider.CreateTxtRecordAsync(matchedZone, recordName, [record.Value], cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    throw new NotSupportedException($"Unsupported DNS record kind '{record.Kind}'.");
            }
        }

        return matchedZone.DnsProvider.PropagationDelay;
    }

    public async Task<bool> RequiresManualBindingAsync(string hostName, CancellationToken cancellationToken = default)
    {
        try
        {
            await FindBindableZoneAsync(hostName, cancellationToken).ConfigureAwait(false);
            return false;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            return true;
        }
    }

    /// <summary>
    /// Finds the matching DNS zone for <paramref name="hostName"/> among the DNS providers that
    /// support custom-domain provisioning, and its relative record name within that zone. Throws
    /// the same way <see cref="ProvisionAsync"/> documents — this is the shared decision logic
    /// both that method and <see cref="RequiresManualBindingAsync"/> are built on.
    /// </summary>
    private async Task<(DnsZone Zone, string RelativeRecordName)> FindBindableZoneAsync(string hostName, CancellationToken cancellationToken)
    {
        var capableProviders = dnsProviders.Where(p => p.SupportsCustomDomainProvisioning).ToArray();

        if (capableProviders.Length == 0)
        {
            throw new NotSupportedException($"Cannot automatically bind '{hostName}': no configured DNS provider supports automatic custom-domain provisioning today (Azure DNS only). Bind the domain to the site manually.");
        }

        DnsZone? matchedZone = null;

        foreach (var provider in capableProviders)
        {
            var zones = await provider.ListZonesAsync(cancellationToken).ConfigureAwait(false);
            var match = zones.FindDnsZone(hostName);

            if (match is not null && (matchedZone is null || match.Name.Length > matchedZone.Name.Length))
            {
                matchedZone = match;
            }
        }

        if (matchedZone is null)
        {
            throw new InvalidOperationException($"No DNS zone was found for hostname '{hostName}'. Bind the domain to the site manually, or register a matching DNS zone with the bot.");
        }

        var relativeRecordName = DnsZoneExtensions.GetRelativeRecordName(hostName, matchedZone);

        if (relativeRecordName.Length == 0)
        {
            throw new NotSupportedException($"Cannot automatically bind '{hostName}': it is the apex/root of DNS zone '{matchedZone.Name}', which cannot be CNAME'd to an App Service site. Bind this domain to the site manually.");
        }

        return (matchedZone, relativeRecordName);
    }
}
