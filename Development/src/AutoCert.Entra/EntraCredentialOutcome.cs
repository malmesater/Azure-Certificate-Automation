using System.Text.Json.Serialization;

namespace AutoCert.Entra;

/// <summary>Outcome classification for a single credential rotation attempt.</summary>
/// <remarks>
/// Decorated with <see cref="JsonStringEnumConverter"/> directly on the type for the same reason
/// as <c>AutoCert.Distribution.DistributionOutcome</c> — guarantees string serialization
/// regardless of which <c>JsonSerializerOptions</c> instance the HTTP pipeline uses.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EntraCredentialOutcome
{
    /// <summary>A new credential was added and the previous one (if any) was removed.</summary>
    Succeeded,

    /// <summary>No action was required (e.g. the current credential is not yet due for rotation).</summary>
    Skipped,

    /// <summary>The rotation attempt failed. See the result's error detail for the reason.</summary>
    Failed
}
