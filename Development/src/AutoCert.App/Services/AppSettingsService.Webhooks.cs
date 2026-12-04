using System.Text.Json;

using AutoCert.App.Models;
using AutoCert.App.Options;

namespace AutoCert.App.Services;

public partial class AppSettingsService
{
    /// <summary>Applies a webhook target add/update/remove to the app settings being written.</summary>
    private static void ApplyWebhookTargets(UpdateSettingsRequest request, IDictionary<string, string> properties)
    {
        if (request.WebhookTargetRemove is not null && request.WebhookTargetUpsert is not null)
        {
            throw new ArgumentException("webhookTargetRemove and webhookTargetUpsert are mutually exclusive.", nameof(request));
        }

        if (request.WebhookTargetRemove is not null)
        {
            var targets = LoadWebhookTargets(properties);
            targets.RemoveAll(target => target.Id == request.WebhookTargetRemove);
            SaveWebhookTargets(properties, targets);
        }
        else if (request.WebhookTargetUpsert is not null)
        {
            var upsert = request.WebhookTargetUpsert;

            if (upsert.Events.Count == 0 || upsert.Events.Any(name => !Enum.TryParse<WebhookEvents>(name, out _)))
            {
                throw new ArgumentException("Webhook target events contain an invalid value.", nameof(request));
            }

            if (!Enum.TryParse<WebhookPayloadType>(upsert.PayloadType, out var payloadType))
            {
                throw new ArgumentException($"Unknown webhook payload type '{upsert.PayloadType}'.", nameof(request));
            }

            var events = upsert.Events.Aggregate(WebhookEvents.None, (accumulated, name) => accumulated | Enum.Parse<WebhookEvents>(name));
            var targets = LoadWebhookTargets(properties);

            // Same client-generated-id-for-a-new-entry convention as AcmeAccountUpsert above.
            var existingIndex = !string.IsNullOrWhiteSpace(upsert.Id) ? targets.FindIndex(target => target.Id == upsert.Id) : -1;

            if (existingIndex >= 0)
            {
                // Blank endpoint on submit means "keep the existing one" — the URL is never echoed
                // back by GetSnapshot, so this is the only way to edit a target's other fields
                // without re-entering it (same convention as the EAB HMAC key / secret DNS fields).
                var endpoint = !string.IsNullOrWhiteSpace(upsert.Endpoint) ? ParseAbsoluteUri(upsert.Endpoint, "Webhook endpoint") : targets[existingIndex].Endpoint;

                targets[existingIndex] = new WebhookTarget { Id = targets[existingIndex].Id, Endpoint = endpoint, Events = events, PayloadType = payloadType, Label = upsert.Label };
            }
            else
            {
                if (string.IsNullOrWhiteSpace(upsert.Endpoint))
                {
                    throw new ArgumentException("A webhook endpoint is required.", nameof(request));
                }

                targets.Add(new WebhookTarget
                {
                    Id = !string.IsNullOrWhiteSpace(upsert.Id) ? upsert.Id : Guid.NewGuid().ToString("n"),
                    Endpoint = ParseAbsoluteUri(upsert.Endpoint, "Webhook endpoint"),
                    Events = events,
                    PayloadType = payloadType,
                    Label = upsert.Label
                });
            }

            SaveWebhookTargets(properties, targets);
        }
    }

    private static List<WebhookTarget> LoadWebhookTargets(IDictionary<string, string> properties)
    {
        if (properties.TryGetValue("AutoCert__Webhook__TargetsJson", out var json) && !string.IsNullOrWhiteSpace(json))
        {
            try
            {
                return JsonSerializer.Deserialize<List<WebhookTarget>>(json) ?? [];
            }
            catch (JsonException)
            {
                return [];
            }
        }

        // Legacy scalar webhook, migrated in-place the first time a target is added/edited/removed.
        if (properties.TryGetValue("AutoCert__Webhook__Endpoint", out var legacyEndpoint)
            && !string.IsNullOrWhiteSpace(legacyEndpoint)
            && Uri.TryCreate(legacyEndpoint, UriKind.Absolute, out var endpointUri))
        {
            var events = properties.TryGetValue("AutoCert__Webhook__Events", out var legacyEvents) && Enum.TryParse<WebhookEvents>(legacyEvents, out var parsedEvents)
                ? parsedEvents
                : WebhookEvents.All;
            var payloadType = properties.TryGetValue("AutoCert__Webhook__PayloadType", out var legacyPayloadType) && Enum.TryParse<WebhookPayloadType>(legacyPayloadType, out var parsedPayloadType)
                ? parsedPayloadType
                : WebhookPayloadType.Auto;

            return [new WebhookTarget { Id = "legacy", Endpoint = endpointUri, Events = events, PayloadType = payloadType }];
        }

        return [];
    }

    private static void SaveWebhookTargets(IDictionary<string, string> properties, List<WebhookTarget> targets)
    {
        properties["AutoCert__Webhook__TargetsJson"] = JsonSerializer.Serialize(targets);

        // Structured storage is authoritative now — clear the legacy scalar keys so they can't
        // shadow it or confuse a future read, and drop the very old pre-structured scalar setting too.
        properties.Remove("AutoCert__Webhook__Endpoint");
        properties.Remove("AutoCert__Webhook__Events");
        properties.Remove("AutoCert__Webhook__PayloadType");
        properties.Remove("AutoCert__Webhook");
    }

}
