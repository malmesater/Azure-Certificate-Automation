using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

/// <summary>
/// A DNS provider's field metadata: everything on <see cref="ProviderFieldDescriptor"/>, plus the
/// DNS-only zone-list rendering hint below.
/// </summary>
public class DnsProviderFieldDescriptor : ProviderFieldDescriptor
{
    /// <summary>
    /// True for a field whose value encodes a list of Azure DNS zone pins (see
    /// <c>AzureDnsZoneReference</c> — "resourceGroup/zoneName" or "subscriptionId/resourceGroup/zoneName"
    /// entries). The web UI renders this as a repeatable subscription/resource-group/zone-name row
    /// editor instead of a plain text field.
    /// </summary>
    [JsonPropertyName("isZoneList")]
    public bool IsZoneList { get; set; }
}
