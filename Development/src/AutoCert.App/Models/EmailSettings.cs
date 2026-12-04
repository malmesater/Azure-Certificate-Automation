using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

public class EmailSettings
{
    // None, Graph, or Smtp.
    [JsonPropertyName("provider")]
    public string Provider { get; set; } = "None";

    // Graph channel: mailbox to send "from". Not a secret.
    [JsonPropertyName("graphSenderUserPrincipalName")]
    public string? GraphSenderUserPrincipalName { get; set; }

    // SMTP channel. Host/port/useSsl/username/fromAddress are not secrets.
    [JsonPropertyName("smtpHost")]
    public string? SmtpHost { get; set; }

    [JsonPropertyName("smtpPort")]
    public int SmtpPort { get; set; } = 587;

    [JsonPropertyName("smtpUseSsl")]
    public bool SmtpUseSsl { get; set; } = true;

    [JsonPropertyName("smtpUsername")]
    public string? SmtpUsername { get; set; }

    // Write-only on submit: blank (with a password already configured) means "keep the existing
    // password", same convention as the webhook endpoint / EAB HMAC key. Never populated when
    // returned from AppSettingsService.GetSnapshot().
    [JsonPropertyName("smtpPassword")]
    public string? SmtpPassword { get; set; }

    [JsonPropertyName("smtpPasswordConfigured")]
    public bool SmtpPasswordConfigured { get; set; }

    [JsonPropertyName("smtpFromAddress")]
    public string? SmtpFromAddress { get; set; }

    /// <summary>Every recipient group currently configured, sharing this channel. See <see cref="EmailRecipientGroupSummary"/> — add/edit/remove happens one group at a time via <see cref="UpdateSettingsRequest"/>.</summary>
    [JsonPropertyName("recipientGroups")]
    public IReadOnlyList<EmailRecipientGroupSummary> RecipientGroups { get; set; } = [];
}

public class EmailRecipientGroupSummary
{
    [JsonPropertyName("id")]
    public required string Id { get; set; }

    [JsonPropertyName("label")]
    public string? Label { get; set; }

    // Not a secret — always echoed back in full, unlike the webhook endpoint.
    [JsonPropertyName("recipients")]
    public IReadOnlyList<string> Recipients { get; set; } = [];

    // Subset of Completed, Failed, AutomationFailed, CredentialRotated, CredentialRotationFailed, UpdateAvailable.
    [JsonPropertyName("events")]
    public IReadOnlyList<string> Events { get; set; } = [];
}

public class EmailRecipientGroupUpsertRequest
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("label")]
    public string? Label { get; set; }

    [JsonPropertyName("recipients")]
    public IReadOnlyList<string> Recipients { get; set; } = [];

    [JsonPropertyName("events")]
    public IReadOnlyList<string> Events { get; set; } = [];
}
