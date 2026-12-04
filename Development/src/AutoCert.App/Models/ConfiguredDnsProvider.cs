using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

/// <summary>
/// One DNS provider type that currently has credentials configured (i.e. at least one of its
/// options is set via app settings). Several of these can coexist — see
/// <see cref="SettingsSnapshot.ConfiguredDnsProviders"/> — since the backend already runs every
/// configured provider concurrently (<c>Program.cs</c>'s <c>IEnumerable&lt;IDnsProvider&gt;</c>
/// registration); only the Settings web UI used to be limited to editing one at a time.
/// </summary>
public class ConfiguredDnsProvider
{
    [JsonPropertyName("key")]
    public required string Key { get; set; }

    [JsonPropertyName("displayName")]
    public required string DisplayName { get; set; }

    [JsonPropertyName("fields")]
    public required IReadOnlyList<DnsProviderFieldValue> Fields { get; set; }
}
