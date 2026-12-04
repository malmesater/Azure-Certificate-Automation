using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

/// <summary>
/// The configured value of one <see cref="ProviderFieldDescriptor"/>, as returned to the web UI.
/// A secret field's <see cref="Value"/> is always null — <see cref="HasValue"/> is the only signal
/// that one is configured, which is what lets the UI render its "unchanged if left blank"
/// placeholder without ever echoing the credential back.
/// </summary>
public class ProviderFieldValue
{
    [JsonPropertyName("name")]
    public required string Name { get; set; }

    [JsonPropertyName("value")]
    public string? Value { get; set; }

    [JsonPropertyName("hasValue")]
    public required bool HasValue { get; set; }

    [JsonPropertyName("isSecret")]
    public required bool IsSecret { get; set; }
}
