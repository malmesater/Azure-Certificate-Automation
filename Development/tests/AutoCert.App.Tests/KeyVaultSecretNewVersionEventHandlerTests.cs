using System.Text.Json;

using AutoCert.App.Functions.EventGrid;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class KeyVaultSecretNewVersionEventHandlerTests
{
    [Theory]
    [InlineData("Microsoft.KeyVault.SecretNewVersionCreated", true)]
    [InlineData("Microsoft.KeyVault.CertificateNewVersionCreated", true)]
    [InlineData("Microsoft.KeyVault.CertificateNearExpiry", false)]
    [InlineData("Microsoft.Storage.BlobCreated", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSupportedEventType_MatchesOnlyKvNewVersionEvents(string? eventType, bool expected)
    {
        Assert.Equal(expected, KeyVaultSecretNewVersionEventHandler.IsSupportedEventType(eventType));
    }

    [Fact]
    public void ComputeInstanceId_ProducesPrefixedDeterministicId()
    {
        var id1 = KeyVaultSecretNewVersionEventHandler.ComputeInstanceId("example-com", "abc123");
        var id2 = KeyVaultSecretNewVersionEventHandler.ComputeInstanceId("example-com", "abc123");

        Assert.Equal("dist-eg-example-com-abc123", id1);
        Assert.Equal(id1, id2);
    }

    [Fact]
    public void ComputeInstanceId_StripsInvalidCharactersFromCertificateNameAndVersion()
    {
        // Durable rejects instance ids containing certain characters.
        var id = KeyVaultSecretNewVersionEventHandler.ComputeInstanceId("api/example.com", "v1@build");

        Assert.Equal("dist-eg-apiexamplecom-v1build", id);
    }

    [Theory]
    [InlineData("", "abc")]
    [InlineData("cert", "")]
    [InlineData(null, "abc")]
    public void ComputeInstanceId_RejectsBlankInputs(string? certificateName, string version)
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            KeyVaultSecretNewVersionEventHandler.ComputeInstanceId(certificateName!, version));
    }

    [Fact]
    public void KeyVaultNewVersionEventData_DeserializesAzureSchemaPayload()
    {
        var payload = """
            {
              "Id": "https://kv.vault.azure.net/secrets/example-com/abc123",
              "VaultName": "kv-example",
              "ObjectType": "Secret",
              "ObjectName": "example-com",
              "Version": "abc123",
              "NBF": 1704067200,
              "EXP": 1711843200
            }
            """;

        var data = JsonSerializer.Deserialize<KeyVaultNewVersionEventData>(payload);

        Assert.NotNull(data);
        Assert.Equal("kv-example", data!.VaultName);
        Assert.Equal("Secret", data.ObjectType);
        Assert.Equal("example-com", data.ObjectName);
        Assert.Equal("abc123", data.Version);
        Assert.Equal(1704067200, data.NotBefore);
        Assert.Equal(1711843200, data.Expires);
    }
}
