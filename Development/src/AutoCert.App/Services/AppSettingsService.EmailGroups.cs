using System.Text.Json;

using AutoCert.App.Models;
using AutoCert.App.Options;

namespace AutoCert.App.Services;

public partial class AppSettingsService
{
    /// <summary>Applies an email recipient group add/update/remove to the app settings being written.</summary>
    private static void ApplyEmailRecipientGroups(UpdateSettingsRequest request, IDictionary<string, string> properties)
    {
        if (request.EmailRecipientGroupRemove is not null && request.EmailRecipientGroupUpsert is not null)
        {
            throw new ArgumentException("emailRecipientGroupRemove and emailRecipientGroupUpsert are mutually exclusive.", nameof(request));
        }

        if (request.EmailRecipientGroupRemove is not null)
        {
            var groups = LoadEmailRecipientGroups(properties);
            groups.RemoveAll(group => group.Id == request.EmailRecipientGroupRemove);

            var currentProvider = properties.TryGetValue("AutoCert__Email__Provider", out var currentProviderValue) ? currentProviderValue : "None";

            if (groups.Count == 0 && !string.Equals(currentProvider, "None", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Cannot remove the last recipient group while an e-mail provider is enabled — disable the e-mail provider first.", nameof(request));
            }

            SaveEmailRecipientGroups(properties, groups);
        }
        else if (request.EmailRecipientGroupUpsert is not null)
        {
            var upsert = request.EmailRecipientGroupUpsert;

            if (upsert.Recipients.Count == 0)
            {
                throw new ArgumentException("At least one recipient address is required.", nameof(request));
            }

            if (upsert.Events.Count == 0 || upsert.Events.Any(name => !Enum.TryParse<WebhookEvents>(name, out _)))
            {
                throw new ArgumentException("Recipient group events contain an invalid value.", nameof(request));
            }

            var events = upsert.Events.Aggregate(WebhookEvents.None, (accumulated, name) => accumulated | Enum.Parse<WebhookEvents>(name));
            var groups = LoadEmailRecipientGroups(properties);

            // Same client-generated-id-for-a-new-entry convention as AcmeAccountUpsert above.
            var existingIndex = !string.IsNullOrWhiteSpace(upsert.Id) ? groups.FindIndex(group => group.Id == upsert.Id) : -1;

            if (existingIndex >= 0)
            {
                groups[existingIndex] = new EmailRecipientGroup { Id = groups[existingIndex].Id, Recipients = upsert.Recipients, Events = events, Label = upsert.Label };
            }
            else
            {
                groups.Add(new EmailRecipientGroup { Id = !string.IsNullOrWhiteSpace(upsert.Id) ? upsert.Id : Guid.NewGuid().ToString("n"), Recipients = upsert.Recipients, Events = events, Label = upsert.Label });
            }

            SaveEmailRecipientGroups(properties, groups);
        }
    }

    private static List<EmailRecipientGroup> LoadEmailRecipientGroups(IDictionary<string, string> properties)
    {
        if (properties.TryGetValue("AutoCert__Email__RecipientGroupsJson", out var json) && !string.IsNullOrWhiteSpace(json))
        {
            try
            {
                return JsonSerializer.Deserialize<List<EmailRecipientGroup>>(json) ?? [];
            }
            catch (JsonException)
            {
                return [];
            }
        }

        // Legacy scalar recipient list, migrated in-place the first time a group is added/edited/removed.
        if (properties.TryGetValue("AutoCert__Email__AutomationOwnerEmail", out var legacyRecipients) && !string.IsNullOrWhiteSpace(legacyRecipients))
        {
            var events = properties.TryGetValue("AutoCert__Email__Events", out var legacyEvents) && Enum.TryParse<WebhookEvents>(legacyEvents, out var parsedEvents)
                ? parsedEvents
                : WebhookEvents.All;

            return [new EmailRecipientGroup { Id = "legacy", Recipients = EmailOptions.SplitRecipients(legacyRecipients), Events = events }];
        }

        return [];
    }

    private static void SaveEmailRecipientGroups(IDictionary<string, string> properties, List<EmailRecipientGroup> groups)
    {
        properties["AutoCert__Email__RecipientGroupsJson"] = JsonSerializer.Serialize(groups);

        // Structured storage is authoritative now — clear the legacy scalar keys so they can't
        // shadow it or confuse a future read.
        properties.Remove("AutoCert__Email__AutomationOwnerEmail");
        properties.Remove("AutoCert__Email__Events");
    }
}
