using System.Text.Json;

using AutoCert.App.Models;
using AutoCert.App.Options;
using AutoCert.App.Settings;

namespace AutoCert.App.Services;

public partial class AppSettingsService
{
    /// <summary>App setting holding the JSON-encoded target list — the non-secret half of the configuration.</summary>
    private const string ServiceDeskTargetsJsonKey = "AutoCert__ServiceDesk__TargetsJson";

    /// <summary>
    /// The flat settings that configured the single pre-Phase-44 service desk. Cleared once the
    /// structured target list takes over, so they can never shadow it.
    /// </summary>
    private static readonly string[] LegacyServiceDeskKeys =
    [
        "AutoCert__ServiceDesk__Provider",
        "AutoCert__ServiceDesk__BaseUrl",
        "AutoCert__ServiceDesk__Username",
        "AutoCert__ServiceDesk__Password",
        "AutoCert__ServiceDesk__ApiToken",
        "AutoCert__ServiceDesk__Group",
        "AutoCert__ServiceDesk__RequesterEmail",
        "AutoCert__ServiceDesk__Events"
    ];

    /// <summary>
    /// Applies a service desk target add/update/remove to the app settings being written.
    /// Internal rather than private so the tests can exercise it directly: <see cref="UpdateAsync"/>
    /// is the only caller and it needs a live ARM client, which would otherwise leave the
    /// credential handling and the legacy migration below untested.
    /// </summary>
    internal static void ApplyServiceDeskTargets(UpdateSettingsRequest request, IDictionary<string, string> properties)
    {
        if (request.ServiceDeskTargetRemove is not null && request.ServiceDeskTargetUpsert is not null)
        {
            throw new ArgumentException("serviceDeskTargetRemove and serviceDeskTargetUpsert are mutually exclusive.", nameof(request));
        }

        if (request.ServiceDeskTargetRemove is not null)
        {
            var targets = LoadServiceDeskTargets(properties);
            targets.RemoveAll(target => target.Id == request.ServiceDeskTargetRemove);
            SaveServiceDeskTargets(properties, targets);
        }
        else if (request.ServiceDeskTargetUpsert is not null)
        {
            var targets = LoadServiceDeskTargets(properties);
            var upsert = request.ServiceDeskTargetUpsert;

            // The id becomes part of an app setting name (AutoCert__ServiceDesk__{id}__ApiToken), and
            // Azure rejects anything but letters, digits and underscores there. Refuse it here as a
            // 400 with a reason instead of letting the ARM write fail as an opaque 500.
            if (!string.IsNullOrWhiteSpace(upsert.Id) && !upsert.Id.All(character => char.IsAsciiLetterOrDigit(character) || character == '_'))
            {
                throw new ArgumentException("A service desk target id may only contain letters, digits and underscores.", nameof(request));
            }

            // Same client-generated-id-for-a-new-entry convention as AcmeAccountUpsert/WebhookTargetUpsert.
            var existingIndex = !string.IsNullOrWhiteSpace(upsert.Id) ? targets.FindIndex(target => target.Id == upsert.Id) : -1;
            var existing = existingIndex >= 0 ? targets[existingIndex] : null;

            var providerKey = !string.IsNullOrWhiteSpace(upsert.ProviderKey) ? upsert.ProviderKey : existing?.ProviderKey;
            var descriptor = ServiceDeskProviderCatalog.Find(providerKey)
                ?? throw new ArgumentException($"Unknown service desk provider '{providerKey}'.", nameof(request));

            if (upsert.Events.Count == 0 || upsert.Events.Any(name => !Enum.TryParse<WebhookEvents>(name, out _)))
            {
                throw new ArgumentException("Service desk target events contain an invalid value.", nameof(request));
            }

            var events = upsert.Events.Aggregate(WebhookEvents.None, (accumulated, name) => accumulated | Enum.Parse<WebhookEvents>(name));

            // Blank base URL on an edit means "keep the existing one", matching the webhook target
            // and secret-field conventions.
            var baseUrl = !string.IsNullOrWhiteSpace(upsert.BaseUrl)
                ? ParseAbsoluteUri(upsert.BaseUrl, "Service desk base URL")
                : existing?.BaseUrl ?? throw new ArgumentException("A service desk base URL is required.", nameof(request));

            // Changing a target's provider discards the previous provider's credentials: they are
            // meaningless to the new one, and leaving them behind would keep stale secrets in app
            // settings forever.
            var carriedSecrets = existing is not null && existing.ProviderKey == descriptor.Key ? existing.Secrets : [];

            var (fields, secrets) = BuildServiceDeskFieldValues(descriptor, upsert.Fields, carriedSecrets);

            var target = new ServiceDeskTarget
            {
                Id = existing?.Id ?? (!string.IsNullOrWhiteSpace(upsert.Id) ? upsert.Id : Guid.NewGuid().ToString("n")),
                ProviderKey = descriptor.Key,
                BaseUrl = baseUrl,
                Events = events,
                Label = upsert.Label,
                Fields = fields,
                Secrets = secrets
            };

            if (existingIndex >= 0)
            {
                targets[existingIndex] = target;
            }
            else
            {
                targets.Add(target);
            }

            SaveServiceDeskTargets(properties, targets);
        }
    }

    /// <summary>
    /// Splits a submitted field dictionary into the non-secret values stored in the target list and
    /// the credentials stored one-per-app-setting, applying the catalog's required/default rules.
    /// </summary>
    private static (Dictionary<string, string> Fields, Dictionary<string, string> Secrets) BuildServiceDeskFieldValues(
        ServiceDeskProviderDescriptor descriptor,
        IReadOnlyDictionary<string, string>? submitted,
        IReadOnlyDictionary<string, string> existingSecrets)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var secrets = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var field in descriptor.Fields)
        {
            var submittedValue = submitted?.GetValueOrDefault(field.Name);

            if (!string.IsNullOrWhiteSpace(submittedValue))
            {
                (field.IsSecret ? secrets : fields)[field.Name] = submittedValue;

                continue;
            }

            // Blank secret fields mean "keep the existing value" so an unrelated edit never forces
            // the operator to re-enter every credential. Blank non-secret fields fall back to the
            // field's default, or are cleared.
            if (field.IsSecret)
            {
                if (existingSecrets.TryGetValue(field.Name, out var existingSecret))
                {
                    secrets[field.Name] = existingSecret;
                }
            }
            else if (field.DefaultValue is not null)
            {
                fields[field.Name] = field.DefaultValue;
            }
        }

        var missingRequired = descriptor.Fields
            .Where(field => field.Required)
            .Where(field => !fields.ContainsKey(field.Name) && !secrets.ContainsKey(field.Name))
            .Select(field => field.Label)
            .ToArray();

        if (missingRequired.Length > 0)
        {
            throw new ArgumentException($"Missing required field(s) for {descriptor.DisplayName}: {string.Join(", ", missingRequired)}.", nameof(descriptor));
        }

        if (descriptor.AnyOfRequiredFields.Count > 0
            && !descriptor.AnyOfRequiredFields.Any(name => fields.ContainsKey(name) || secrets.ContainsKey(name)))
        {
            var labels = descriptor.AnyOfRequiredFields
                .Select(name => descriptor.Fields.FirstOrDefault(field => field.Name == name)?.Label ?? name);

            throw new ArgumentException($"{descriptor.DisplayName} requires at least one of: {string.Join(", ", labels)}.", nameof(descriptor));
        }

        return (fields, secrets);
    }

    /// <summary>
    /// Reads the configured targets, transparently migrating a legacy single-provider deployment
    /// into an equivalent one-entry list. Each target's credentials are re-attached from their own
    /// app settings, since they are never stored in the JSON blob.
    /// </summary>
    private static List<ServiceDeskTarget> LoadServiceDeskTargets(IDictionary<string, string> properties)
    {
        if (properties.TryGetValue(ServiceDeskTargetsJsonKey, out var json) && !string.IsNullOrWhiteSpace(json))
        {
            List<ServiceDeskTarget> targets;

            try
            {
                targets = JsonSerializer.Deserialize<List<ServiceDeskTarget>>(json) ?? [];
            }
            catch (JsonException)
            {
                return [];
            }

            foreach (var target in targets)
            {
                var prefix = ServiceDeskSecretPrefix(target.Id);

                foreach (var field in ServiceDeskProviderCatalog.Find(target.ProviderKey)?.Fields.Where(field => field.IsSecret) ?? [])
                {
                    if (properties.TryGetValue(prefix + field.Name, out var secret) && !string.IsNullOrWhiteSpace(secret))
                    {
                        target.Secrets[field.Name] = secret;
                    }
                }
            }

            return targets;
        }

        // Legacy flat settings, migrated in-place the first time a target is added/edited/removed —
        // the same approach LoadWebhookTargets takes for the legacy scalar webhook endpoint.
        if (!properties.TryGetValue("AutoCert__ServiceDesk__Provider", out var legacyProvider)
            || ServiceDeskProviderCatalog.Find(legacyProvider) is null
            || !properties.TryGetValue("AutoCert__ServiceDesk__BaseUrl", out var legacyBaseUrl)
            || !Uri.TryCreate(legacyBaseUrl, UriKind.Absolute, out var legacyBaseUri))
        {
            return [];
        }

        var events = properties.TryGetValue("AutoCert__ServiceDesk__Events", out var legacyEvents) && Enum.TryParse<WebhookEvents>(legacyEvents, out var parsedEvents)
            ? parsedEvents
            : WebhookEvents.All;

        var legacyTarget = new ServiceDeskTarget
        {
            Id = "legacy",
            ProviderKey = ServiceDeskProviderCatalog.Find(legacyProvider)!.Key,
            BaseUrl = legacyBaseUri,
            Events = events
        };

        foreach (var field in ServiceDeskProviderCatalog.Find(legacyProvider)!.Fields)
        {
            if (properties.TryGetValue($"AutoCert__ServiceDesk__{field.Name}", out var value) && !string.IsNullOrWhiteSpace(value))
            {
                (field.IsSecret ? legacyTarget.Secrets : legacyTarget.Fields)[field.Name] = value;
            }
        }

        return [legacyTarget];
    }

    private static void SaveServiceDeskTargets(IDictionary<string, string> properties, List<ServiceDeskTarget> targets)
    {
        // Secrets are JsonIgnored on ServiceDeskTarget, so this blob is credential-free by
        // construction rather than by remembering to strip anything here.
        properties[ServiceDeskTargetsJsonKey] = JsonSerializer.Serialize(targets);

        // Every per-target secret is rewritten from scratch below, so clearing all of them first
        // is what makes removing a target — or switching one to a provider with different
        // credentials — leave nothing stale behind.
        foreach (var key in properties.Keys.Where(IsServiceDeskSecretKey).ToArray())
        {
            properties.Remove(key);
        }

        foreach (var target in targets)
        {
            foreach (var (name, value) in target.Secrets)
            {
                properties[ServiceDeskSecretPrefix(target.Id) + name] = value;
            }
        }

        // Structured storage is authoritative now.
        foreach (var key in LegacyServiceDeskKeys)
        {
            properties.Remove(key);
        }
    }

    private static string ServiceDeskSecretPrefix(string targetId) => $"AutoCert__ServiceDesk__{targetId}__";

    /// <summary>
    /// True for a per-target credential key (<c>AutoCert__ServiceDesk__{targetId}__{field}</c>).
    /// The trailing separator is what distinguishes those from the legacy flat keys, which have no
    /// segment between the prefix and the field name.
    /// </summary>
    private static bool IsServiceDeskSecretKey(string key) =>
        key.StartsWith("AutoCert__ServiceDesk__", StringComparison.Ordinal)
        && key.AsSpan("AutoCert__ServiceDesk__".Length).Contains("__", StringComparison.Ordinal);
}
