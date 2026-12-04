using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

public class AcmeSettings
{
    [JsonPropertyName("endpoint")]
    public required string Endpoint { get; set; }

    [JsonPropertyName("contacts")]
    public required string Contacts { get; set; }

    /// <summary>
    /// Every ACME account (External Account Binding credential set) currently configured. Most
    /// CAs (Let's Encrypt, and most commercial CAs used via a custom endpoint) only ever need one;
    /// some require a separate account per certificate product — see
    /// <see cref="AcmeAccountSummary"/>. Add/edit/remove happens one account at a time via
    /// <see cref="UpdateSettingsRequest"/>.
    /// </summary>
    [JsonPropertyName("accounts")]
    public IReadOnlyList<AcmeAccountSummary> Accounts { get; set; } = [];

    // Defaults pre-filled in the "Add Certificate" dialog for a brand-new certificate's key.
    [JsonPropertyName("defaultKeyType")]
    public string DefaultKeyType { get; set; } = "RSA";

    [JsonPropertyName("defaultKeySize")]
    public int DefaultKeySize { get; set; } = 2048;

    [JsonPropertyName("defaultKeyCurveName")]
    public string DefaultKeyCurveName { get; set; } = "P-256";
}

public class AcmeAccountSummary
{
    [JsonPropertyName("id")]
    public required string Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("eabKeyId")]
    public string? EabKeyId { get; set; }

    // Read-only: true when an HMAC key is already configured server-side, so the UI can show
    // "unchanged if left blank" instead of forcing re-entry.
    [JsonPropertyName("eabHmacKeyConfigured")]
    public bool EabHmacKeyConfigured { get; set; }

    [JsonPropertyName("eabAlgorithm")]
    public string? EabAlgorithm { get; set; }

    [JsonPropertyName("isDefault")]
    public bool IsDefault { get; set; }
}

/// <summary>
/// Add/edit one ACME account. Blank <see cref="EabHmacKey"/> with a non-null <see cref="Id"/> means
/// "keep the existing HMAC key" (same convention as secret fields elsewhere) — it is never echoed
/// back by GetSnapshot, so this is the only way to edit an account without re-entering it.
/// </summary>
public class AcmeAccountUpsertRequest
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("eabKeyId")]
    public string? EabKeyId { get; set; }

    [JsonPropertyName("eabHmacKey")]
    public string? EabHmacKey { get; set; }

    [JsonPropertyName("eabAlgorithm")]
    public string EabAlgorithm { get; set; } = "HS256";

    [JsonPropertyName("isDefault")]
    public bool IsDefault { get; set; }
}
