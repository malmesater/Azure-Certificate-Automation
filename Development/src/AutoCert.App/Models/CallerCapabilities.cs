using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

/// <summary>
/// What the signed-in caller may see and do, derived from their app roles
/// (<see cref="Services.AppRoleService"/>). Returned by <c>GET /api/me</c> and used by the SPA to
/// hide whole navigation sections a caller's roles don't grant, instead of only discovering a
/// missing permission from a 403 after the fact.
/// </summary>
public class CallerCapabilities
{
    [JsonPropertyName("canReadCertificates")]
    public required bool CanReadCertificates { get; set; }

    [JsonPropertyName("canIssueCertificate")]
    public required bool CanIssueCertificate { get; set; }

    [JsonPropertyName("canRevokeCertificate")]
    public required bool CanRevokeCertificate { get; set; }

    [JsonPropertyName("canReadDistributionTargets")]
    public required bool CanReadDistributionTargets { get; set; }

    [JsonPropertyName("canManageDistributionTargets")]
    public required bool CanManageDistributionTargets { get; set; }

    [JsonPropertyName("canReadEntraDirectory")]
    public required bool CanReadEntraDirectory { get; set; }

    [JsonPropertyName("canManageEntraCredentials")]
    public required bool CanManageEntraCredentials { get; set; }

    [JsonPropertyName("canReadSettings")]
    public required bool CanReadSettings { get; set; }

    [JsonPropertyName("isAdmin")]
    public required bool IsAdmin { get; set; }

    /// <summary>
    /// Scope names the caller may tag an automation or Entra credential target with — the scopes
    /// their group memberships grant via the configured scope groups, sorted. The add/update
    /// endpoints reject any other scope (<see cref="Services.AppRoleService.CanAccessScope"/>), so
    /// the SPA offers exactly this list. Empty when no scope groups are configured or the caller
    /// belongs to none of them.
    /// </summary>
    [JsonPropertyName("assignableScopes")]
    public required IReadOnlyList<string> AssignableScopes { get; set; }
}
