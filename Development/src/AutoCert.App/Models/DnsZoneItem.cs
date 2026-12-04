using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

public class DnsZoneItem
{
    [JsonPropertyName("name")]
    public required string Name { get; set; }
}
