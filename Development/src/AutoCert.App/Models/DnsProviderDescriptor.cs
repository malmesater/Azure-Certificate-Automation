using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

public class DnsProviderDescriptor
{
    [JsonPropertyName("key")]
    public required string Key { get; set; }

    [JsonPropertyName("displayName")]
    public required string DisplayName { get; set; }

    [JsonPropertyName("fields")]
    public required IReadOnlyList<DnsProviderFieldDescriptor> Fields { get; set; }
}
