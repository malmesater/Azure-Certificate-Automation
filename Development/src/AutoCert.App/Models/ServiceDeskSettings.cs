using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

public class ServiceDeskSettings
{
    // None, ServiceNow, or Zammad.
    [JsonPropertyName("provider")]
    public string Provider { get; set; } = "None";

    [JsonPropertyName("baseUrl")]
    public string? BaseUrl { get; set; }

    [JsonPropertyName("username")]
    public string? Username { get; set; }

    // Write-only on submit: blank (with a password already configured) means "keep the existing
    // password", same convention as the webhook endpoint / EAB HMAC key. Never populated when
    // returned from AppSettingsService.GetSnapshot().
    [JsonPropertyName("password")]
    public string? Password { get; set; }

    [JsonPropertyName("passwordConfigured")]
    public bool PasswordConfigured { get; set; }

    // Write-only, same "blank means unchanged" convention as Password. Zammad only.
    [JsonPropertyName("apiToken")]
    public string? ApiToken { get; set; }

    [JsonPropertyName("apiTokenConfigured")]
    public bool ApiTokenConfigured { get; set; }

    // Zammad ticket group. Ignored by ServiceNow.
    [JsonPropertyName("group")]
    public string? Group { get; set; }

    // Zammad ticket "customer" (reporter) e-mail. Ignored by ServiceNow.
    [JsonPropertyName("requesterEmail")]
    public string? RequesterEmail { get; set; }

    // Subset of Completed, Failed, AutomationFailed, CredentialRotated, CredentialRotationFailed, UpdateAvailable.
    [JsonPropertyName("events")]
    public IReadOnlyList<string> Events { get; set; } = [];

    /// <summary>
    /// Read-only: populated by GetSettings, ignored by UpdateSettings (targets are managed via
    /// <c>serviceDeskTargetUpsert</c>/<c>serviceDeskTargetRemove</c>). A deployment still on the
    /// legacy single-provider settings above reports them here as one synthesized target, so the
    /// web UI only ever has to deal with this list.
    /// </summary>
    [JsonPropertyName("targets")]
    public IReadOnlyList<ServiceDeskTargetSummary> Targets { get; set; } = [];
}
