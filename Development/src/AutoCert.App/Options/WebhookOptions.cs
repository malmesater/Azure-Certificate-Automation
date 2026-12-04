using System.Text.Json;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AutoCert.App.Options;

public class WebhookOptions
{
    // Legacy scalar fields, kept for backward compatibility with deployments configured before
    // multiple webhook targets existed. EffectiveTargets falls back to a single target built from
    // these whenever Targets is empty — see below.
    public Uri? Endpoint { get; set; }

    public WebhookEvents Events { get; set; } = WebhookEvents.All;

    public WebhookPayloadType PayloadType { get; set; } = WebhookPayloadType.Auto;

    // JSON-encoded List<WebhookTarget> — see AppSettingsService for the add/edit/remove CRUD that
    // maintains this. Parsed into Targets by PostConfigure below.
    public string? TargetsJson { get; set; }

    public IReadOnlyList<WebhookTarget> Targets { get; set; } = [];

    /// <summary>
    /// The targets notifications should actually be sent to: <see cref="Targets"/> when any are
    /// configured, otherwise a single target synthesized from the legacy scalar
    /// <see cref="Endpoint"/>/<see cref="Events"/>/<see cref="PayloadType"/> fields (or none at
    /// all). Computed at read time so this works whether the instance came through DI binding
    /// (Targets populated by PostConfigure) or was constructed directly (e.g. in tests).
    /// </summary>
    public IReadOnlyList<WebhookTarget> EffectiveTargets =>
        Targets.Count > 0
            ? Targets
            : Endpoint is not null
                ? [new WebhookTarget { Id = "legacy", Endpoint = Endpoint, Events = Events, PayloadType = PayloadType }]
                : [];
}

/// <summary>One configured webhook destination. Several can be configured at once, each with its own subset of events.</summary>
public class WebhookTarget
{
    public required string Id { get; set; }

    public required Uri Endpoint { get; set; }

    public WebhookEvents Events { get; set; } = WebhookEvents.All;

    public WebhookPayloadType PayloadType { get; set; } = WebhookPayloadType.Auto;

    /// <summary>Optional free-form name shown in the web UI (e.g. "Teams — failures").</summary>
    public string? Label { get; set; }
}

[Flags]
public enum WebhookEvents
{
    None = 0,
    Completed = 1,
    Failed = 2,
    UpdateAvailable = 4,
    CredentialRotated = 8,
    CredentialRotationFailed = 16,

    /// <summary>Pushing a certificate to one of the registered automation targets (a machine, App Service, gateway, ...) failed.</summary>
    AutomationFailed = 32,
    All = Completed | Failed | UpdateAvailable | CredentialRotated | CredentialRotationFailed | AutomationFailed
}

public enum WebhookPayloadType
{
    Auto,
    Generic,
    Teams,
    Slack
}

internal static class WebhookOptionsExtensions
{
    public static IServiceCollection AddWebhookOptions(this IServiceCollection services, IConfigurationSection section)
    {
        services.AddOptions<WebhookOptions>()
                .Bind(section)
                .PostConfigure(options =>
                {
                    // AutoCert__Webhook was a scalar URL before structured webhook options were introduced.
                    if (options.Endpoint is null && Uri.TryCreate(section.Value, UriKind.Absolute, out var endpoint))
                    {
                        options.Endpoint = endpoint;
                    }

                    if (!string.IsNullOrWhiteSpace(options.TargetsJson))
                    {
                        try
                        {
                            options.Targets = JsonSerializer.Deserialize<List<WebhookTarget>>(options.TargetsJson) ?? [];
                        }
                        catch (JsonException)
                        {
                            options.Targets = [];
                        }
                    }
                })
                .Validate(options => options.Endpoint is not null || string.IsNullOrWhiteSpace(section.Value), "Legacy webhook endpoint must be an absolute URI.")
                .Validate(options => options.Endpoint is null || options.Endpoint.IsAbsoluteUri, "Webhook endpoint must be an absolute URI.")
                .Validate(options => Enum.IsDefined(options.PayloadType), "Webhook payload type is invalid.")
                .Validate(options => (options.Events & ~WebhookEvents.All) == 0, "Webhook events contain an invalid value.")
                .Validate(options => options.Targets.All(target => (target.Events & ~WebhookEvents.All) == 0), "A webhook target's events contain an invalid value.");

        return services;
    }
}
