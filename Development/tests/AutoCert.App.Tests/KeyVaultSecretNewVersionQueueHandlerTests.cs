using System.Text;
using System.Text.Json;

using AutoCert.App.Functions.EventGrid;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class KeyVaultSecretNewVersionQueueHandlerTests
{
    private const string SingleEventJson = """
        {
          "id": "11111111-1111-1111-1111-111111111111",
          "topic": "/subscriptions/sub/resourceGroups/rg/providers/Microsoft.KeyVault/vaults/kv-example",
          "subject": "example-com",
          "eventType": "Microsoft.KeyVault.SecretNewVersionCreated",
          "eventTime": "2026-08-10T12:00:00Z",
          "dataVersion": "1",
          "data": {
            "Id": "https://kv-example.vault.azure.net/secrets/example-com/abc123",
            "VaultName": "kv-example",
            "ObjectType": "Secret",
            "ObjectName": "example-com",
            "Version": "abc123"
          }
        }
        """;

    private const string ArrayEventJson = """
        [
          {
            "id": "11111111-1111-1111-1111-111111111111",
            "topic": "/subscriptions/sub/resourceGroups/rg/providers/Microsoft.KeyVault/vaults/kv-example",
            "subject": "example-com",
            "eventType": "Microsoft.KeyVault.SecretNewVersionCreated",
            "eventTime": "2026-08-10T12:00:00Z",
            "dataVersion": "1",
            "data": { "ObjectName": "example-com", "Version": "abc123" }
          },
          {
            "id": "22222222-2222-2222-2222-222222222222",
            "topic": "/subscriptions/sub/resourceGroups/rg/providers/Microsoft.KeyVault/vaults/kv-example",
            "subject": "example-com",
            "eventType": "Microsoft.KeyVault.CertificateNewVersionCreated",
            "eventTime": "2026-08-10T12:00:01Z",
            "dataVersion": "1",
            "data": { "ObjectName": "example-com", "Version": "abc123" }
          }
        ]
        """;

    [Fact]
    public void ParseQueueMessage_ParsesPlainJsonSingleEvent()
    {
        var events = KeyVaultSecretNewVersionQueueHandler.ParseQueueMessage(SingleEventJson);

        var single = Assert.Single(events);
        Assert.Equal("Microsoft.KeyVault.SecretNewVersionCreated", single.EventType);
        Assert.Equal("11111111-1111-1111-1111-111111111111", single.Id);
    }

    [Fact]
    public void ParseQueueMessage_ParsesPlainJsonEventArray()
    {
        var events = KeyVaultSecretNewVersionQueueHandler.ParseQueueMessage(ArrayEventJson);

        Assert.Equal(2, events.Length);
        Assert.Equal("Microsoft.KeyVault.SecretNewVersionCreated", events[0].EventType);
        Assert.Equal("Microsoft.KeyVault.CertificateNewVersionCreated", events[1].EventType);
    }

    [Fact]
    public void ParseQueueMessage_FallsBackToBase64ForSingleEvent()
    {
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(SingleEventJson));

        var events = KeyVaultSecretNewVersionQueueHandler.ParseQueueMessage(base64);

        var single = Assert.Single(events);
        Assert.Equal("Microsoft.KeyVault.SecretNewVersionCreated", single.EventType);
    }

    [Fact]
    public void ParseQueueMessage_FallsBackToBase64ForEventArray()
    {
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(ArrayEventJson));

        var events = KeyVaultSecretNewVersionQueueHandler.ParseQueueMessage(base64);

        Assert.Equal(2, events.Length);
    }

    [Fact]
    public void ParseQueueMessage_ThrowsWhenNeitherPlainJsonNorBase64()
    {
        // Not valid JSON, and the spaces/punctuation are outside the base64 alphabet too.
        Assert.ThrowsAny<Exception>(() => KeyVaultSecretNewVersionQueueHandler.ParseQueueMessage("the quick brown fox!"));
    }

    [Fact]
    public void ParseQueueMessage_ThrowsWhenBase64DecodesToNonJson()
    {
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("not json at all"));

        Assert.ThrowsAny<JsonException>(() => KeyVaultSecretNewVersionQueueHandler.ParseQueueMessage(base64));
    }

    [Fact]
    public void ParseQueueMessage_ParsesCertificateNearExpiryEvent()
    {
        const string json = """
            {
              "id": "33333333-3333-3333-3333-333333333333",
              "topic": "/subscriptions/sub/resourceGroups/rg/providers/Microsoft.KeyVault/vaults/kv-example",
              "subject": "example-com",
              "eventType": "Microsoft.KeyVault.CertificateNearExpiry",
              "eventTime": "2026-08-11T12:00:00Z",
              "dataVersion": "1",
              "data": {
                "VaultName": "kv-example",
                "ObjectType": "Certificate",
                "ObjectName": "example-com",
                "Version": "abc123"
              }
            }
            """;

        var events = KeyVaultSecretNewVersionQueueHandler.ParseQueueMessage(json);

        var single = Assert.Single(events);
        Assert.Equal("Microsoft.KeyVault.CertificateNearExpiry", single.EventType);
    }

    [Fact]
    public void QueueName_MatchesTheBicepModuleLiteral()
    {
        // deploy/bot/azuredeploy.bicep's eventGridQueueName variable must be kept equal to this by
        // hand — Bicep cannot reference a C# constant. This test only guards the C# side.
        Assert.Equal("kv-secret-new-version-events", KeyVaultSecretNewVersionQueueHandler.QueueName);
    }
}
