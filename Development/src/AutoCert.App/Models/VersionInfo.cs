using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

/// <summary>
/// The running version and, when the release source could be reached, the newest published one.
/// Returned by <c>GET /api/version</c> so the web UI can say when an update is available.
/// </summary>
public class VersionInfo
{
    [JsonPropertyName("current")]
    public required string Current { get; set; }

    /// <summary>The newest published version, or null when it could not be determined (no release source, network failure).</summary>
    [JsonPropertyName("latest")]
    public string? Latest { get; set; }

    [JsonPropertyName("updateAvailable")]
    public bool UpdateAvailable { get; set; }

    /// <summary>Where the newest release is described — its GitHub Release page. Null for a release storage source.</summary>
    [JsonPropertyName("releaseUrl")]
    public string? ReleaseUrl { get; set; }
}
