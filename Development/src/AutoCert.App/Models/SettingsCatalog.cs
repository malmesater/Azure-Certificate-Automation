using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

public class SettingsCatalog
{
    [JsonPropertyName("dnsProviders")]
    public required IReadOnlyList<DnsProviderDescriptor> DnsProviders { get; set; }

    /// <summary>Every service desk product a target can be configured against — see <see cref="ServiceDeskProviderDescriptor"/>.</summary>
    [JsonPropertyName("serviceDesks")]
    public IReadOnlyList<ServiceDeskProviderDescriptor> ServiceDesks { get; set; } = [];
}
