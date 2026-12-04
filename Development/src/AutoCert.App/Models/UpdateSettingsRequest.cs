using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

public class UpdateSettingsRequest
{
    [JsonPropertyName("acme")]
    public AcmeSettings? Acme { get; set; }

    /// <summary>Add or edit one ACME account. Mutually exclusive with <see cref="AcmeAccountRemove"/>.</summary>
    [JsonPropertyName("acmeAccountUpsert")]
    public AcmeAccountUpsertRequest? AcmeAccountUpsert { get; set; }

    /// <summary>Id of a configured ACME account to remove. Mutually exclusive with <see cref="AcmeAccountUpsert"/>.</summary>
    [JsonPropertyName("acmeAccountRemove")]
    public string? AcmeAccountRemove { get; set; }

    /// <summary>
    /// The pre-Phase-44 single-service-desk block. Superseded by
    /// <see cref="ServiceDeskTargetUpsert"/>/<see cref="ServiceDeskTargetRemove"/>, and kept for
    /// one release so existing API callers keep working.
    /// </summary>
    [JsonPropertyName("serviceDesk")]
    public ServiceDeskSettings? ServiceDesk { get; set; }

    /// <summary>Add or edit one service desk target. Mutually exclusive with <see cref="ServiceDeskTargetRemove"/>.</summary>
    [JsonPropertyName("serviceDeskTargetUpsert")]
    public ServiceDeskTargetUpsertRequest? ServiceDeskTargetUpsert { get; set; }

    /// <summary>Id of a configured service desk target to remove. Mutually exclusive with <see cref="ServiceDeskTargetUpsert"/>.</summary>
    [JsonPropertyName("serviceDeskTargetRemove")]
    public string? ServiceDeskTargetRemove { get; set; }

    /// <summary>Saves the shared e-mail channel (provider/SMTP/Graph fields) only — recipient groups go through <see cref="EmailRecipientGroupUpsert"/>/<see cref="EmailRecipientGroupRemove"/>.</summary>
    [JsonPropertyName("email")]
    public EmailSettings? Email { get; set; }

    [JsonPropertyName("branding")]
    public BrandingSettings? Branding { get; set; }

    /// <summary>Add or edit one webhook target. Mutually exclusive with <see cref="WebhookTargetRemove"/>.</summary>
    [JsonPropertyName("webhookTargetUpsert")]
    public WebhookTargetUpsertRequest? WebhookTargetUpsert { get; set; }

    /// <summary>Id of a configured webhook target to remove. Mutually exclusive with <see cref="WebhookTargetUpsert"/>.</summary>
    [JsonPropertyName("webhookTargetRemove")]
    public string? WebhookTargetRemove { get; set; }

    /// <summary>Add or edit one e-mail recipient group. Mutually exclusive with <see cref="EmailRecipientGroupRemove"/>.</summary>
    [JsonPropertyName("emailRecipientGroupUpsert")]
    public EmailRecipientGroupUpsertRequest? EmailRecipientGroupUpsert { get; set; }

    /// <summary>Id of a configured e-mail recipient group to remove. Mutually exclusive with <see cref="EmailRecipientGroupUpsert"/>.</summary>
    [JsonPropertyName("emailRecipientGroupRemove")]
    public string? EmailRecipientGroupRemove { get; set; }

    /// <summary>Key of the DNS provider being added or edited in this request (upsert). Mutually exclusive with <see cref="DnsProviderRemove"/>.</summary>
    [JsonPropertyName("dnsProviderType")]
    public string? DnsProviderType { get; set; }

    [JsonPropertyName("dnsProviderFields")]
    public Dictionary<string, string>? DnsProviderFields { get; set; }

    /// <summary>Key of a configured DNS provider to remove. Mutually exclusive with <see cref="DnsProviderType"/>.</summary>
    [JsonPropertyName("dnsProviderRemove")]
    public string? DnsProviderRemove { get; set; }

    /// <summary>Add or edit one scope group mapping (Phase 40 Part 2). Mutually exclusive with <see cref="ScopeGroupRemove"/>.</summary>
    [JsonPropertyName("scopeGroupUpsert")]
    public ScopeGroupUpsertRequest? ScopeGroupUpsert { get; set; }

    /// <summary>Id of a configured scope group mapping to remove. Mutually exclusive with <see cref="ScopeGroupUpsert"/>.</summary>
    [JsonPropertyName("scopeGroupRemove")]
    public string? ScopeGroupRemove { get; set; }

    /// <summary>
    /// Whether to restart the Function App now so this (and any other previously-saved but
    /// not-yet-applied) change actually takes effect. False by default — app settings changes
    /// don't take effect until a restart regardless, so callers can save several changes in a row
    /// (e.g. two DNS providers, three ACME accounts) and only pay for one restart at the end
    /// instead of one per save. A request can set this with no other fields to just restart.
    /// </summary>
    [JsonPropertyName("restartService")]
    public bool RestartService { get; set; }
}
