using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

/// <summary>
/// One configured service desk destination, as returned by
/// <c>AppSettingsService.GetSnapshot()</c>. Credentials are never included — each secret field
/// comes back as a <see cref="ProviderFieldValue"/> with <c>hasValue</c> set and no value, the
/// same convention <see cref="ConfiguredDnsProvider"/> uses.
/// </summary>
public class ServiceDeskTargetSummary
{
    [JsonPropertyName("id")]
    public required string Id { get; set; }

    /// <summary>A <c>ServiceDeskProviderCatalog</c> key — matches a <see cref="ServiceDeskProviderDescriptor.Key"/>.</summary>
    [JsonPropertyName("providerKey")]
    public required string ProviderKey { get; set; }

    /// <summary>The provider's display name, denormalized so the UI can list targets without joining against the catalog.</summary>
    [JsonPropertyName("displayName")]
    public required string DisplayName { get; set; }

    [JsonPropertyName("baseUrl")]
    public required string BaseUrl { get; set; }

    [JsonPropertyName("label")]
    public string? Label { get; set; }

    [JsonPropertyName("events")]
    public IReadOnlyList<string> Events { get; set; } = [];

    [JsonPropertyName("fields")]
    public IReadOnlyList<ProviderFieldValue> Fields { get; set; } = [];
}

/// <summary>
/// Add or edit one service desk target. Blank secret fields mean "keep the existing value", and a
/// blank <see cref="BaseUrl"/> on an edit means "keep the existing base URL" — the same
/// conventions <see cref="WebhookTargetUpsertRequest"/> and the DNS provider fields use.
/// </summary>
public class ServiceDeskTargetUpsertRequest
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("providerKey")]
    public string? ProviderKey { get; set; }

    [JsonPropertyName("baseUrl")]
    public string? BaseUrl { get; set; }

    [JsonPropertyName("label")]
    public string? Label { get; set; }

    [JsonPropertyName("events")]
    public IReadOnlyList<string> Events { get; set; } = [];

    /// <summary>Provider field values keyed by the catalog field's <c>Name</c>, secret and non-secret alike.</summary>
    [JsonPropertyName("fields")]
    public Dictionary<string, string>? Fields { get; set; }
}
