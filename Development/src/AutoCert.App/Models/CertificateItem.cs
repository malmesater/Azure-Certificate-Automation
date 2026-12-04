using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

public class CertificateItem
{
    [JsonPropertyName("vaultName")]
    public required string VaultName { get; set; }

    [JsonPropertyName("id")]
    public required Uri Id { get; set; }

    [JsonPropertyName("name")]
    public required string Name { get; set; }

    [JsonPropertyName("dnsNames")]
    public required IReadOnlyList<string> DnsNames { get; set; }

    [JsonPropertyName("dnsProviderName")]
    public required string DnsProviderName { get; set; }

    [JsonPropertyName("createdOn")]
    public DateTimeOffset CreatedOn { get; set; }

    [JsonPropertyName("expiresOn")]
    public DateTimeOffset ExpiresOn { get; set; }

    [JsonPropertyName("x509Thumbprint")]
    public string? X509Thumbprint { get; set; }

    [JsonPropertyName("keyType")]
    public string? KeyType { get; set; }

    [JsonPropertyName("keySize")]
    public int? KeySize { get; set; }

    [JsonPropertyName("keyCurveName")]
    public string? KeyCurveName { get; set; }

    [JsonPropertyName("reuseKey")]
    public bool? ReuseKey { get; set; }

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    /// <summary>Whether automatic ACME renewal runs for this certificate — distinct from <see cref="Enabled"/> (the Key Vault certificate's own enabled state).</summary>
    [JsonPropertyName("rotationEnabled")]
    public bool RotationEnabled { get; set; } = true;

    [JsonPropertyName("isIssuedByAutoCert")]
    public bool IsIssuedByAutoCert { get; set; }

    [JsonPropertyName("isSameEndpoint")]
    public bool IsSameEndpoint { get; set; }

    [JsonPropertyName("acmeEndpoint")]
    public string? AcmeEndpoint { get; set; }

    [JsonPropertyName("dnsAlias")]
    public string? DnsAlias { get; set; }

    [JsonPropertyName("profile")]
    public string? Profile { get; set; }

    /// <summary>Which configured ACME account issued/renews this certificate. Null means the default account.</summary>
    [JsonPropertyName("acmeAccountId")]
    public string? AcmeAccountId { get; set; }

    [JsonPropertyName("tags")]
    public IReadOnlyDictionary<string, string>? Tags { get; set; }
}
