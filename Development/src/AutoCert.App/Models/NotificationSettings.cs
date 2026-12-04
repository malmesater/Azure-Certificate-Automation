using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

/// <summary>Every webhook target currently configured. See <see cref="WebhookTargetSummary"/> — add/edit/remove happens one target at a time via <see cref="UpdateSettingsRequest"/>.</summary>
public class NotificationSettings
{
    [JsonPropertyName("targets")]
    public IReadOnlyList<WebhookTargetSummary> Targets { get; set; } = [];
}

public class WebhookTargetSummary
{
    [JsonPropertyName("id")]
    public required string Id { get; set; }

    [JsonPropertyName("label")]
    public string? Label { get; set; }

    // Subset of Completed, Failed, AutomationFailed, CredentialRotated, CredentialRotationFailed, UpdateAvailable.
    [JsonPropertyName("events")]
    public IReadOnlyList<string> Events { get; set; } = [];

    // Auto, Generic, Teams, or Slack.
    [JsonPropertyName("payloadType")]
    public string PayloadType { get; set; } = "Auto";
}

/// <summary>Add/edit one webhook target. Blank <see cref="Endpoint"/> with a non-null <see cref="Id"/> means "keep the existing endpoint" (same convention as secret fields elsewhere) — the URL is never echoed back by GetSnapshot, so this is the only way to edit a target without re-entering its URL.</summary>
public class WebhookTargetUpsertRequest
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("endpoint")]
    public string? Endpoint { get; set; }

    [JsonPropertyName("label")]
    public string? Label { get; set; }

    [JsonPropertyName("events")]
    public IReadOnlyList<string> Events { get; set; } = [];

    [JsonPropertyName("payloadType")]
    public string PayloadType { get; set; } = "Auto";
}
