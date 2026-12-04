using System.Text.Json;
using System.Text.Json.Serialization;

using AutoCert.App.Settings;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AutoCert.App.Options;

public class ServiceDeskOptions
{
    // Legacy scalar fields, kept for backward compatibility with deployments configured before
    // multiple service desk targets existed. EffectiveTargets falls back to a single target built
    // from these whenever Targets is empty — see below. Same shape as WebhookOptions' legacy
    // Endpoint/Events/PayloadType trio.
    /// <summary>
    /// A <c>ServiceDeskProviderCatalog</c> key, or "None"/blank for a deployment with no service
    /// desk configured. Was an enum before the catalog existed; the two values it could hold
    /// ("ServiceNow", "Zammad") are catalog keys verbatim, so no configured value changed meaning.
    /// </summary>
    public string? Provider { get; set; }

    public Uri? BaseUrl { get; set; }

    public string? Username { get; set; }

    public string? Password { get; set; }

    // Zammad "HTTP Token Authentication" — preferred over username/password when set.
    public string? ApiToken { get; set; }

    // Zammad ticket group; ignored by ServiceNow.
    public string? Group { get; set; }

    // Zammad ticket "customer" (reporter) e-mail; ignored by ServiceNow.
    public string? RequesterEmail { get; set; }

    public WebhookEvents Events { get; set; } = WebhookEvents.All;

    // JSON-encoded List<ServiceDeskTarget> — see AppSettingsService.ServiceDeskTargets.cs for the
    // add/edit/remove CRUD that maintains this. Parsed into Targets by PostConfigure below, which
    // then layers each target's secret fields on top from their own app settings (secrets are
    // deliberately never stored in this blob — see ServiceDeskTarget.Secrets).
    public string? TargetsJson { get; set; }

    public IReadOnlyList<ServiceDeskTarget> Targets { get; set; } = [];

    /// <summary>
    /// The targets tickets should actually be opened in: <see cref="Targets"/> when any are
    /// configured, otherwise a single target synthesized from the legacy scalar
    /// <see cref="Provider"/>/<see cref="BaseUrl"/>/credential fields (or none at all). Computed at
    /// read time so this works whether the instance came through DI binding (Targets populated by
    /// PostConfigure) or was constructed directly (e.g. in tests).
    /// </summary>
    public IReadOnlyList<ServiceDeskTarget> EffectiveTargets =>
        Targets.Count > 0
            ? Targets
            : BaseUrl is not null && ServiceDeskProviderCatalog.Find(Provider) is not null
                ? [BuildLegacyTarget()]
                : [];

    /// <summary>
    /// Maps the legacy flat settings onto the catalog field names their provider declares, so a
    /// pre-Phase-44 deployment is indistinguishable from a single configured target downstream.
    /// </summary>
    private ServiceDeskTarget BuildLegacyTarget()
    {
        var target = new ServiceDeskTarget
        {
            Id = "legacy",
            ProviderKey = ServiceDeskProviderCatalog.Find(Provider)!.Key,
            BaseUrl = BaseUrl!,
            Events = Events
        };

        AddIfSet(target.Fields, "Username", Username);
        AddIfSet(target.Fields, "Group", Group);
        AddIfSet(target.Fields, "RequesterEmail", RequesterEmail);
        AddIfSet(target.Secrets, "Password", Password);
        AddIfSet(target.Secrets, "ApiToken", ApiToken);

        return target;

        static void AddIfSet(Dictionary<string, string> values, string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                values[name] = value;
            }
        }
    }
}

/// <summary>
/// One configured service desk destination. Several can be configured at once, each with its own
/// provider, credentials and subset of events — the same shape <see cref="WebhookTarget"/> already
/// has for webhooks.
/// </summary>
public class ServiceDeskTarget
{
    public required string Id { get; set; }

    /// <summary>A <c>ServiceDeskProviderCatalog</c> key — "ServiceNow", "Zammad", …</summary>
    public required string ProviderKey { get; set; }

    public required Uri BaseUrl { get; set; }

    public WebhookEvents Events { get; set; } = WebhookEvents.All;

    /// <summary>Optional free-form name shown in the web UI (e.g. "Jira — failures only").</summary>
    public string? Label { get; set; }

    /// <summary>
    /// The target's non-secret provider fields, keyed by the catalog field's <c>Name</c>. Stored
    /// inside <see cref="ServiceDeskOptions.TargetsJson"/> along with the rest of the target.
    /// </summary>
    public Dictionary<string, string> Fields { get; set; } = [];

    /// <summary>
    /// The target's credential fields, keyed by the catalog field's <c>Name</c>. Deliberately kept
    /// out of the serialized target: each one lives in its own
    /// <c>AutoCert__ServiceDesk__{Id}__{FieldName}</c> application setting, so a single credential
    /// can be swapped for a Key Vault reference later — impossible once it is buried inside a JSON
    /// blob. Populated from configuration by <c>AddServiceDeskOptions</c>'s PostConfigure.
    /// </summary>
    [JsonIgnore]
    public Dictionary<string, string> Secrets { get; set; } = [];
}

internal static class ServiceDeskOptionsExtensions
{
    public static IServiceCollection AddServiceDeskOptions(this IServiceCollection services, IConfigurationSection section)
    {
        services.AddOptions<ServiceDeskOptions>()
                .Bind(section)
                .PostConfigure(options =>
                {
                    if (string.IsNullOrWhiteSpace(options.TargetsJson))
                    {
                        return;
                    }

                    List<ServiceDeskTarget> targets;

                    try
                    {
                        targets = JsonSerializer.Deserialize<List<ServiceDeskTarget>>(options.TargetsJson) ?? [];
                    }
                    catch (JsonException)
                    {
                        options.Targets = [];

                        return;
                    }

                    // Secrets live one-per-app-setting under the target's own prefix rather than in
                    // TargetsJson, so they are read back here and re-attached to their target.
                    foreach (var target in targets)
                    {
                        var targetSection = section.GetSection(target.Id);
                        var descriptor = ServiceDeskProviderCatalog.Find(target.ProviderKey);

                        foreach (var field in descriptor?.Fields.Where(field => field.IsSecret) ?? [])
                        {
                            var value = targetSection[field.Name];

                            if (!string.IsNullOrWhiteSpace(value))
                            {
                                target.Secrets[field.Name] = value;
                            }
                        }
                    }

                    options.Targets = targets;
                })
                .Validate(options => IsUnconfigured(options.Provider) || ServiceDeskProviderCatalog.Find(options.Provider) is not null, "Service desk provider is invalid.")
                .Validate(options => IsUnconfigured(options.Provider) || options.BaseUrl is not null, "Service desk base URL is required when a provider is configured.")
                .Validate(options => options.BaseUrl is null || options.BaseUrl.IsAbsoluteUri, "Service desk base URL must be an absolute URI.")
                .Validate(options => (options.Events & ~WebhookEvents.All) == 0, "Service desk events contain an invalid value.")
                .Validate(options => options.Targets.All(target => target.BaseUrl.IsAbsoluteUri), "A service desk target's base URL must be an absolute URI.")
                .Validate(options => options.Targets.All(target => (target.Events & ~WebhookEvents.All) == 0), "A service desk target's events contain an invalid value.")
                .Validate(options => options.Targets.All(target => ServiceDeskProviderCatalog.Find(target.ProviderKey) is not null), "A service desk target names an unknown provider.");

        return services;
    }

    /// <summary>
    /// True for the legacy "no service desk" values — blank, or the literal "None" the pre-catalog
    /// enum used as its zero value and which existing deployments still have written.
    /// </summary>
    internal static bool IsUnconfigured(string? provider) =>
        string.IsNullOrWhiteSpace(provider) || string.Equals(provider, "None", StringComparison.OrdinalIgnoreCase);
}
