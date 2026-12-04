using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

/// <summary>One Azure resource the bot's identity can see, offered as a pick-list entry when registering an automation.</summary>
public class AzureResourceItem
{
    [JsonPropertyName("id")]
    public required string Id { get; set; }

    [JsonPropertyName("name")]
    public required string Name { get; set; }

    [JsonPropertyName("resourceGroup")]
    public required string ResourceGroup { get; set; }

    [JsonPropertyName("subscriptionId")]
    public required string SubscriptionId { get; set; }

    [JsonPropertyName("subscriptionName")]
    public string? SubscriptionName { get; set; }

    [JsonPropertyName("location")]
    public string? Location { get; set; }
}
