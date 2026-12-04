using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

/// <summary>
/// Editable settings on an already-issued certificate: which DNS provider it renews through
/// (e.g. after moving DNS to a new provider), whether automatic rotation runs at all, and which
/// configured ACME account renews it. No re-issuance happens — the next scheduled renewal picks
/// up the new metadata. See <see cref="Extensions.CertificateExtensions.UpdateCertificateMetadata"/>.
/// </summary>
public class CertificateSettingsUpdateItem : IValidatableObject
{
    [JsonPropertyName("dnsProviderName")]
    public required string DnsProviderName { get; set; }

    [JsonPropertyName("rotationEnabled")]
    public bool RotationEnabled { get; set; } = true;

    /// <summary>Which configured ACME account should renew this certificate going forward. Null means the default account — most relevant for a certificate not originally issued by AutoCert, which has none recorded yet.</summary>
    [JsonPropertyName("acmeAccountId")]
    public string? AcmeAccountId { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(DnsProviderName))
        {
            yield return new ValidationResult($"The {nameof(DnsProviderName)} is required.", [nameof(DnsProviderName)]);
        }
    }
}
