using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

/// <summary>
/// Metadata for one configurable field on a pluggable provider, shared by the DNS provider
/// catalog (<see cref="DnsProviderFieldDescriptor"/>) and the service desk provider catalog
/// (<see cref="ServiceDeskProviderDescriptor"/>). The web UI renders a provider's form straight
/// from these descriptors, and the settings write side uses <see cref="Required"/> and
/// <see cref="IsSecret"/> to validate the submission and decide which app setting each value goes
/// into — so adding a provider never means touching the UI or the settings plumbing.
/// </summary>
public class ProviderFieldDescriptor
{
    /// <summary>Field name, used verbatim as the last segment of the field's app setting key.</summary>
    [JsonPropertyName("name")]
    public required string Name { get; set; }

    [JsonPropertyName("label")]
    public required string Label { get; set; }

    /// <summary>
    /// A credential. Never echoed back to the client (only a "has a value" flag is), and a blank
    /// submitted value means "keep the existing one" rather than "clear it".
    /// </summary>
    [JsonPropertyName("isSecret")]
    public required bool IsSecret { get; set; }

    [JsonPropertyName("required")]
    public required bool Required { get; set; }

    [JsonPropertyName("defaultValue")]
    public string? DefaultValue { get; set; }

    [JsonPropertyName("helpText")]
    public string? HelpText { get; set; }

    /// <summary>
    /// A field whose value is too long for a single-line input — a JSON body template, say. The
    /// web UI renders it as a text area.
    /// </summary>
    [JsonPropertyName("isMultiline")]
    public bool IsMultiline { get; set; }
}
