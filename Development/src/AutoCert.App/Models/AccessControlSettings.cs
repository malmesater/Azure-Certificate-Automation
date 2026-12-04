using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

/// <summary>
/// One configured mapping from an Entra ID security group to a scope name (Phase 40 Part 2) — see
/// <see cref="Options.ScopeGroupOptions"/>. Not a secret, always echoed back in full.
/// </summary>
public class ScopeGroupSummary
{
    [JsonPropertyName("id")]
    public required string Id { get; set; }

    [JsonPropertyName("scopeName")]
    public required string ScopeName { get; set; }

    [JsonPropertyName("entraGroupObjectId")]
    public required string EntraGroupObjectId { get; set; }

    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }
}

public class ScopeGroupUpsertRequest
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("scopeName")]
    public required string ScopeName { get; set; }

    [JsonPropertyName("entraGroupObjectId")]
    public required string EntraGroupObjectId { get; set; }

    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }
}
