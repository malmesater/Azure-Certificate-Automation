using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

public class SettingsSnapshot
{
    [JsonPropertyName("acme")]
    public required AcmeSettings Acme { get; set; }

    [JsonPropertyName("notifications")]
    public required NotificationSettings Notifications { get; set; }

    [JsonPropertyName("serviceDesk")]
    public required ServiceDeskSettings ServiceDesk { get; set; }

    [JsonPropertyName("email")]
    public required EmailSettings Email { get; set; }

    [JsonPropertyName("branding")]
    public required BrandingSettings Branding { get; set; }

    /// <summary>Every DNS provider type that currently has credentials configured — see <see cref="ConfiguredDnsProvider"/>.</summary>
    [JsonPropertyName("configuredDnsProviders")]
    public IReadOnlyList<ConfiguredDnsProvider> ConfiguredDnsProviders { get; set; } = [];

    /// <summary>Every configured Entra security-group-to-scope mapping (Phase 40 Part 2) — see <see cref="ScopeGroupSummary"/>.</summary>
    [JsonPropertyName("scopeGroups")]
    public IReadOnlyList<ScopeGroupSummary> ScopeGroups { get; set; } = [];

    /// <summary>The running app's own version, so the web UI can show which build is actually
    /// deployed — the same value sent as the ACME client's User-Agent.</summary>
    [JsonPropertyName("version")]
    public required string Version { get; set; }
}
