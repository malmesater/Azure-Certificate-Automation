using System.Text.Json;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AutoCert.App.Options;

public class EmailOptions
{
    public EmailProvider Provider { get; set; } = EmailProvider.None;

    // Legacy scalar recipient field (comma-separated), kept for backward compatibility with
    // deployments configured before multiple recipient groups existed. EffectiveRecipientGroups
    // falls back to a single group built from this + Events whenever RecipientGroups is empty.
    public string? AutomationOwnerEmail { get; set; }

    public WebhookEvents Events { get; set; } = WebhookEvents.All;

    // Graph channel: mailbox to send "from" via POST /users/{upn}/sendMail, authenticated as the
    // bot's own identity (see GraphServiceClient registration in EntraServiceCollectionExtensions).
    public string? GraphSenderUserPrincipalName { get; set; }

    // SMTP channel.
    public string? SmtpHost { get; set; }

    public int SmtpPort { get; set; } = 587;

    public bool SmtpUseSsl { get; set; } = true;

    public string? SmtpUsername { get; set; }

    public string? SmtpPassword { get; set; }

    public string? SmtpFromAddress { get; set; }

    // JSON-encoded List<EmailRecipientGroup> — see AppSettingsService for the add/edit/remove CRUD
    // that maintains this. Parsed into RecipientGroups by PostConfigure below. The sender/channel
    // (Provider, Graph/SMTP fields above) stays a single shared configuration — only the recipient
    // list is per-group.
    public string? RecipientGroupsJson { get; set; }

    public IReadOnlyList<EmailRecipientGroup> RecipientGroups { get; set; } = [];

    /// <summary>
    /// The recipient groups notifications should actually be evaluated against: <see cref="RecipientGroups"/>
    /// when any are configured, otherwise a single group synthesized from the legacy
    /// <see cref="AutomationOwnerEmail"/>/<see cref="Events"/> fields (or none at all). Computed at
    /// read time so this works whether the instance came through DI binding (RecipientGroups
    /// populated by PostConfigure) or was constructed directly (e.g. in tests).
    /// </summary>
    public IReadOnlyList<EmailRecipientGroup> EffectiveRecipientGroups =>
        RecipientGroups.Count > 0
            ? RecipientGroups
            : !string.IsNullOrWhiteSpace(AutomationOwnerEmail)
                ? [new EmailRecipientGroup { Id = "legacy", Recipients = SplitRecipients(AutomationOwnerEmail), Events = Events }]
                : [];

    internal static IReadOnlyList<string> SplitRecipients(string? recipients) =>
        (recipients ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>One recipient list + its own event subset. Several can be configured at once, sharing the single Provider/SMTP/Graph channel above.</summary>
public class EmailRecipientGroup
{
    public required string Id { get; set; }

    public required IReadOnlyList<string> Recipients { get; set; }

    public WebhookEvents Events { get; set; } = WebhookEvents.All;

    /// <summary>Optional free-form name shown in the web UI (e.g. "Ops team").</summary>
    public string? Label { get; set; }
}

public enum EmailProvider
{
    None,
    Graph,
    Smtp
}

internal static class EmailOptionsExtensions
{
    public static IServiceCollection AddEmailOptions(this IServiceCollection services, IConfigurationSection section)
    {
        services.AddOptions<EmailOptions>()
                .Bind(section)
                .PostConfigure(options =>
                {
                    if (!string.IsNullOrWhiteSpace(options.RecipientGroupsJson))
                    {
                        try
                        {
                            options.RecipientGroups = JsonSerializer.Deserialize<List<EmailRecipientGroup>>(options.RecipientGroupsJson) ?? [];
                        }
                        catch (JsonException)
                        {
                            options.RecipientGroups = [];
                        }
                    }
                })
                .Validate(options => Enum.IsDefined(options.Provider), "Email provider is invalid.")
                .Validate(options => options.Provider == EmailProvider.None || options.EffectiveRecipientGroups.Count > 0, "At least one recipient group is required when an e-mail provider is configured.")
                .Validate(options => options.Provider != EmailProvider.Graph || !string.IsNullOrWhiteSpace(options.GraphSenderUserPrincipalName), "A Graph sender mailbox (user principal name) is required when the e-mail provider is Graph.")
                .Validate(options => options.Provider != EmailProvider.Smtp || !string.IsNullOrWhiteSpace(options.SmtpHost), "An SMTP host is required when the e-mail provider is Smtp.")
                .Validate(options => (options.Events & ~WebhookEvents.All) == 0, "Email events contain an invalid value.")
                .Validate(options => options.RecipientGroups.All(group => (group.Events & ~WebhookEvents.All) == 0), "A recipient group's events contain an invalid value.");

        return services;
    }
}
