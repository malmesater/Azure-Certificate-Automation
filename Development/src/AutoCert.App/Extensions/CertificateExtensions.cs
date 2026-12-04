using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

using AutoCert.App.Models;

using Azure.Security.KeyVault.Certificates;

namespace AutoCert.App.Extensions;

internal static class CertificateExtensions
{
    public static bool IsIssuedByAutoCert(this CertificateProperties properties)
    {
        if (properties.Tags.ContainsKey(AutoCertTagKey) || properties.Tags.ContainsKey(LegacyAutoCertRenewerTagKey))
        {
            return true;
        }

        return properties.Tags.TryGetValue(LegacyIssuerKey, out var issuer) && issuer == IssuerValue;
    }

    public static bool IsSameEndpoint(this CertificateProperties properties, Uri endpoint)
    {
        var metadata = properties.Tags.GetAutoCertMetadata();

        return metadata is not null && !string.IsNullOrEmpty(metadata.Endpoint) && NormalizeEndpoint(metadata.Endpoint) == endpoint.Host;
    }

    /// <summary>
    /// Whether automatic ACME renewal is allowed to run for this certificate. Absent/null means
    /// enabled — every certificate issued before this flag existed keeps rotating unchanged.
    /// Distinct from <see cref="CertificateProperties.Enabled"/> (the Key Vault certificate's own
    /// enabled state, which also blocks reading the certificate) — this only pauses the ACME
    /// renewal schedule, the certificate stays usable/distributable while paused.
    /// </summary>
    public static bool IsRotationEnabled(this CertificateProperties properties)
        => properties.Tags.GetAutoCertMetadata()?.RotationEnabled ?? true;

    public static CertificateItem ToCertificateItem(this KeyVaultCertificateWithPolicy certificate, string vaultName)
    {
        var dnsNames = certificate.Policy.SubjectAlternativeNames?.DnsNames.ToArray();
        var metadata = certificate.Properties.Tags.GetAutoCertMetadata();

        return new CertificateItem
        {
            VaultName = vaultName,
            Id = certificate.Id,
            Name = certificate.Name,
            DnsNames = dnsNames is { Length: > 0 } ? dnsNames : [certificate.Policy.Subject[3..]],
            DnsProviderName = metadata?.DnsProvider ?? "",
            CreatedOn = certificate.Properties.CreatedOn.GetValueOrDefault(DateTimeOffset.MinValue),
            ExpiresOn = certificate.Properties.ExpiresOn.GetValueOrDefault(DateTimeOffset.MaxValue),
            X509Thumbprint = Convert.ToHexString(certificate.Properties.X509Thumbprint),
            KeyType = certificate.Policy.KeyType.GetValueOrDefault(CertificateKeyType.Rsa).ToString(),
            KeySize = certificate.Policy.KeySize,
            KeyCurveName = certificate.Policy.KeyCurveName?.ToString(),
            ReuseKey = certificate.Policy.ReuseKey,
            Enabled = certificate.Properties.Enabled != false,
            AcmeEndpoint = !string.IsNullOrEmpty(metadata?.Endpoint) ? NormalizeEndpoint(metadata.Endpoint) : "",
            DnsAlias = metadata?.DnsAlias ?? "",
            Profile = metadata?.Profile,
            AcmeAccountId = metadata?.AcmeAccountId,
            RotationEnabled = metadata?.RotationEnabled ?? true,
            Tags = certificate.Properties.Tags.GetCustomCertificateTags()
        };
    }

    public static CertificatePolicyItem ToCertificatePolicyItem(this KeyVaultCertificateWithPolicy certificate, string vaultName)
    {
        var dnsNames = certificate.Policy.SubjectAlternativeNames.DnsNames.ToArray();
        var metadata = certificate.Properties.Tags.GetAutoCertMetadata();

        return new CertificatePolicyItem
        {
            VaultName = vaultName,
            CertificateName = certificate.Name,
            DnsNames = dnsNames.Length > 0 ? dnsNames : [certificate.Policy.Subject[3..]],
            DnsProviderName = metadata?.DnsProvider ?? "",
            KeyType = certificate.Policy.KeyType.GetValueOrDefault(CertificateKeyType.Rsa).ToString(),
            KeySize = certificate.Policy.KeySize,
            KeyCurveName = certificate.Policy.KeyCurveName?.ToString(),
            ReuseKey = certificate.Policy.ReuseKey,
            DnsAlias = metadata?.DnsAlias ?? "",
            Profile = metadata?.Profile,
            AcmeAccountId = metadata?.AcmeAccountId,
            CertificateId = metadata?.CertificateId,
            Tags = certificate.Properties.Tags.GetCustomCertificateTags()
        };
    }

    public static IDictionary<string, string> ToCertificateTags(this CertificatePolicyItem certificatePolicyItem, Uri endpoint)
    {
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (certificatePolicyItem.Tags is not null)
        {
            foreach (var tag in certificatePolicyItem.Tags)
            {
                if (string.IsNullOrWhiteSpace(tag.Key) || string.Equals(tag.Key.Trim(), AutoCertTagKey, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                tags[tag.Key.Trim()] = tag.Value.Trim();
            }
        }

        var metadata = new AutoCertCertificateMetadata
        {
            Endpoint = endpoint.Host,
            DnsProvider = certificatePolicyItem.DnsProviderName,
            DnsAlias = string.IsNullOrEmpty(certificatePolicyItem.DnsAlias) ? null : certificatePolicyItem.DnsAlias,
            Profile = string.IsNullOrWhiteSpace(certificatePolicyItem.Profile) ? null : certificatePolicyItem.Profile.Trim(),
            AcmeAccountId = string.IsNullOrWhiteSpace(certificatePolicyItem.AcmeAccountId) ? null : certificatePolicyItem.AcmeAccountId.Trim()
        };

        tags[AutoCertTagKey] = JsonSerializer.Serialize(metadata, s_jsonOptions);

        return tags;
    }

    public static void SetCertificateId(this IDictionary<string, string> tags, string certificateId)
    {
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentException.ThrowIfNullOrEmpty(certificateId);

        var metadata = tags.GetAutoCertMetadata() ?? new AutoCertCertificateMetadata();

        metadata.CertificateId = certificateId;

        tags[AutoCertTagKey] = JsonSerializer.Serialize(metadata, s_jsonOptions);
    }

    /// <summary>
    /// Updates the DNS provider, rotation-enabled flag, and (optionally) which ACME account
    /// renews an existing certificate's <c>AutoCert</c> tag, leaving every other field
    /// (endpoint, DNS alias, profile, ACME certificate id) untouched. Used by the "edit
    /// certificate settings" flow — no re-issuance, the next scheduled renewal picks up the new
    /// metadata.
    /// </summary>
    /// <param name="acmeAccountId">
    /// Which configured ACME account should renew this certificate going forward. Null/blank
    /// clears it back to the default account — most relevant for a certificate not originally
    /// issued by AutoCert, which has no ACME account recorded yet.
    /// </param>
    public static void UpdateCertificateMetadata(this IDictionary<string, string> tags, string dnsProviderName, bool rotationEnabled, string? acmeAccountId = null)
    {
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentException.ThrowIfNullOrEmpty(dnsProviderName);

        var metadata = tags.GetAutoCertMetadata() ?? new AutoCertCertificateMetadata();

        metadata.DnsProvider = dnsProviderName;
        // Stored only when disabled, so every certificate predating this flag still reads back as
        // enabled via IsRotationEnabled()'s `?? true` fallback.
        metadata.RotationEnabled = rotationEnabled ? null : false;
        metadata.AcmeAccountId = string.IsNullOrWhiteSpace(acmeAccountId) ? null : acmeAccountId.Trim();

        tags[AutoCertTagKey] = JsonSerializer.Serialize(metadata, s_jsonOptions);
    }

    public static bool TryGetCertificateId(this CertificateProperties properties, [NotNullWhen(true)] out string? certificateId)
    {
        var metadata = properties.Tags.GetAutoCertMetadata();

        certificateId = metadata?.CertificateId;

        return !string.IsNullOrEmpty(certificateId);
    }

    /// <summary>Which configured ACME account issued this certificate, so renewal/revocation can reuse it without the caller re-specifying it. Null means the default account.</summary>
    public static string? GetAcmeAccountId(this CertificateProperties properties) =>
        properties.Tags.GetAutoCertMetadata()?.AcmeAccountId;

    private const string AutoCertTagKey = "AutoCert";

    // Legacy tag keys (kept for backward compatibility when reading existing certificates).
    // LegacyAutoCertRenewerTagKey is the single-JSON-tag key used before the [3.0.0.16] rename from
    // "AutoCertRenewer" to "AutoCert" — same JSON shape as AutoCertTagKey, just the old key name, so
    // certificates issued before that rename are still recognized as managed.
    private const string LegacyAutoCertRenewerTagKey = "AutoCertRenewer";
    private const string LegacyIssuerKey = "Issuer";
    private const string LegacyEndpointKey = "Endpoint";
    private const string LegacyDnsProviderKey = "DnsProvider";
    private const string LegacyDnsAliasKey = "DnsAlias";

    // Historical value from before the single-JSON-tag format existed at all — never changes,
    // it records what the product was literally called when that ancient tag was written.
    private const string IssuerValue = "AutoCertRenewer";

    private static readonly JsonSerializerOptions s_jsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static AutoCertCertificateMetadata? GetAutoCertMetadata(this IDictionary<string, string> tags)
    {
        if (tags.TryGetValue(AutoCertTagKey, out var json) && !string.IsNullOrEmpty(json))
        {
            try
            {
                return JsonSerializer.Deserialize<AutoCertCertificateMetadata>(json, s_jsonOptions);
            }
            catch (JsonException)
            {
                // Fall through to legacy tag parsing
            }
        }

        if (tags.TryGetValue(LegacyAutoCertRenewerTagKey, out var legacyJson) && !string.IsNullOrEmpty(legacyJson))
        {
            try
            {
                return JsonSerializer.Deserialize<AutoCertCertificateMetadata>(legacyJson, s_jsonOptions);
            }
            catch (JsonException)
            {
                // Fall through to legacy tag parsing
            }
        }

        if (tags.ContainsKey(LegacyIssuerKey))
        {
            tags.TryGetValue(LegacyEndpointKey, out var endpoint);
            tags.TryGetValue(LegacyDnsProviderKey, out var dnsProvider);
            tags.TryGetValue(LegacyDnsAliasKey, out var dnsAlias);

            return new AutoCertCertificateMetadata
            {
                Endpoint = endpoint,
                DnsProvider = dnsProvider,
                DnsAlias = string.IsNullOrEmpty(dnsAlias) ? null : dnsAlias
            };
        }

        return null;
    }

    private static Dictionary<string, string> GetCustomCertificateTags(this IDictionary<string, string> tags)
    {
        string[] internalTagKeys = tags.Keys.Contains(AutoCertTagKey, StringComparer.OrdinalIgnoreCase)
            ? [AutoCertTagKey]
            : tags.Keys.Contains(LegacyAutoCertRenewerTagKey, StringComparer.OrdinalIgnoreCase)
                ? [LegacyAutoCertRenewerTagKey]
                : [LegacyIssuerKey, LegacyEndpointKey, LegacyDnsProviderKey, LegacyDnsAliasKey];

        return tags
            .Where(tag => !internalTagKeys.Contains(tag.Key, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(tag => tag.Key, tag => tag.Value);
    }

    private static string NormalizeEndpoint(string endpoint) => Uri.TryCreate(endpoint, UriKind.Absolute, out var legacyEndpoint) ? legacyEndpoint.Host : endpoint;

    private sealed class AutoCertCertificateMetadata
    {
        [JsonPropertyName("endpoint")]
        public string? Endpoint { get; init; }

        [JsonPropertyName("dnsProvider")]
        public string? DnsProvider { get; set; }

        [JsonPropertyName("dnsAlias")]
        public string? DnsAlias { get; init; }

        [JsonPropertyName("profile")]
        public string? Profile { get; init; }

        [JsonPropertyName("acmeAccountId")]
        public string? AcmeAccountId { get; set; }

        [JsonPropertyName("certificateId")]
        public string? CertificateId { get; set; }

        /// <summary>Null/absent means enabled — see <see cref="CertificateExtensions.IsRotationEnabled"/>.</summary>
        [JsonPropertyName("rotationEnabled")]
        public bool? RotationEnabled { get; set; }
    }
}
