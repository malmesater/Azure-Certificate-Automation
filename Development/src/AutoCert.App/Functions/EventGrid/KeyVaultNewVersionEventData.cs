using System.Text.Json.Serialization;

namespace AutoCert.App.Functions.EventGrid;

/// <summary>
/// Payload of <c>Microsoft.KeyVault.SecretNewVersionCreated</c> and
/// <c>Microsoft.KeyVault.CertificateNewVersionCreated</c> Event Grid events. Also reused (by
/// <see cref="KeyVaultSecretNewVersionQueueHandler"/>) for <c>Microsoft.KeyVault.CertificateNearExpiry</c>,
/// which shares the same data shape per Key Vault's Event Grid schema despite the type name here.
/// Property naming matches the Azure Event Grid schema (PascalCase).
/// </summary>
/// <remarks>
/// Schema reference:
/// https://learn.microsoft.com/azure/event-grid/event-schema-key-vault
/// </remarks>
public sealed class KeyVaultNewVersionEventData
{
    [JsonPropertyName("Id")]
    public string? Id { get; set; }

    [JsonPropertyName("VaultName")]
    public string? VaultName { get; set; }

    [JsonPropertyName("ObjectType")]
    public string? ObjectType { get; set; }

    [JsonPropertyName("ObjectName")]
    public string? ObjectName { get; set; }

    [JsonPropertyName("Version")]
    public string? Version { get; set; }

    [JsonPropertyName("NBF")]
    public double? NotBefore { get; set; }

    [JsonPropertyName("EXP")]
    public double? Expires { get; set; }
}
