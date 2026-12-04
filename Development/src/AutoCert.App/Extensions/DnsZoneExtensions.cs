using AutoCert.App.Models;
using AutoCert.App.Providers;

namespace AutoCert.App.Extensions;

internal static class DnsZoneExtensions
{
    public static DnsZoneItem ToDnsZoneItem(this DnsZone dnsZone) => new() { Name = dnsZone.Name };

    public static DnsZone? FindDnsZone(this IEnumerable<DnsZone> dnsZones, string dnsName)
    {
        DnsZone? bestMatch = null;

        foreach (var dnsZone in dnsZones)
        {
            if (!IsInZone(dnsName, dnsZone.Name))
            {
                continue;
            }

            if (bestMatch is null || dnsZone.Name.Length > bestMatch.Name.Length)
            {
                bestMatch = dnsZone;
            }
        }

        return bestMatch;
    }

    /// <summary>
    /// Returns <paramref name="dnsRecordName"/> relative to <paramref name="zone"/>'s apex: "" if
    /// <paramref name="dnsRecordName"/> is the zone apex itself, otherwise the record name with
    /// the ".{zone.Name}" suffix stripped.
    /// </summary>
    public static string GetRelativeRecordName(string dnsRecordName, DnsZone zone)
    {
        if (string.Equals(dnsRecordName, zone.Name, StringComparison.OrdinalIgnoreCase))
        {
            return "";
        }

        var zoneSuffix = $".{zone.Name}";

        return dnsRecordName.EndsWith(zoneSuffix, StringComparison.OrdinalIgnoreCase)
            ? dnsRecordName[..^zoneSuffix.Length]
            : dnsRecordName;
    }

    private static bool IsInZone(string dnsName, string zoneName)
    {
        if (dnsName.Length < zoneName.Length)
        {
            return false;
        }

        if (!dnsName.EndsWith(zoneName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return dnsName.Length == zoneName.Length ||
               dnsName[dnsName.Length - zoneName.Length - 1] == '.';
    }
}
