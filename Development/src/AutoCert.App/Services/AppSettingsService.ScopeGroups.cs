using System.Text.Json;
using System.Text.RegularExpressions;

using AutoCert.App.Models;
using AutoCert.App.Options;

namespace AutoCert.App.Services;

public partial class AppSettingsService
{
    // Same shape as DistributionRegistrationService/EntraCredentialRegistrationService's own
    // independent ScopeNameRegex — kept local rather than shared across projects, consistent with
    // how every other allow-list regex in this codebase lives next to what it validates.
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9-]{0,63}$")]
    private static partial Regex ScopeNameRegex();

    [GeneratedRegex("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$")]
    private static partial Regex GuidRegex();

    /// <summary>Applies a scope group add/update/remove to the app settings being written.</summary>
    private static void ApplyScopeGroups(UpdateSettingsRequest request, IDictionary<string, string> properties)
    {
        if (request.ScopeGroupRemove is not null && request.ScopeGroupUpsert is not null)
        {
            throw new ArgumentException("scopeGroupRemove and scopeGroupUpsert are mutually exclusive.", nameof(request));
        }

        if (request.ScopeGroupRemove is not null)
        {
            var groups = LoadScopeGroups(properties);
            groups.RemoveAll(group => group.Id == request.ScopeGroupRemove);
            SaveScopeGroups(properties, groups);
        }
        else if (request.ScopeGroupUpsert is not null)
        {
            var upsert = request.ScopeGroupUpsert;

            if (string.IsNullOrWhiteSpace(upsert.ScopeName) || !ScopeNameRegex().IsMatch(upsert.ScopeName.Trim()))
            {
                throw new ArgumentException("scopeName must be 1-64 characters and contain only letters, numbers, and hyphens.", nameof(request));
            }

            if (string.IsNullOrWhiteSpace(upsert.EntraGroupObjectId) || !GuidRegex().IsMatch(upsert.EntraGroupObjectId.Trim()))
            {
                throw new ArgumentException("entraGroupObjectId must be a GUID.", nameof(request));
            }

            var groups = LoadScopeGroups(properties);

            // Same client-generated-id-for-a-new-entry convention as AcmeAccountUpsert/
            // EmailRecipientGroupUpsert.
            var existingIndex = !string.IsNullOrWhiteSpace(upsert.Id) ? groups.FindIndex(group => group.Id == upsert.Id) : -1;

            var normalized = new ScopeGroupOptions
            {
                Id = existingIndex >= 0 ? groups[existingIndex].Id : (!string.IsNullOrWhiteSpace(upsert.Id) ? upsert.Id : Guid.NewGuid().ToString("n")),
                ScopeName = upsert.ScopeName.Trim().ToLowerInvariant(),
                EntraGroupObjectId = upsert.EntraGroupObjectId.Trim(),
                DisplayName = string.IsNullOrWhiteSpace(upsert.DisplayName) ? null : upsert.DisplayName.Trim()
            };

            if (existingIndex >= 0)
            {
                groups[existingIndex] = normalized;
            }
            else
            {
                groups.Add(normalized);
            }

            SaveScopeGroups(properties, groups);
        }
    }

    private static List<ScopeGroupOptions> LoadScopeGroups(IDictionary<string, string> properties)
    {
        if (properties.TryGetValue("AutoCert__ScopeGroupsJson", out var json) && !string.IsNullOrWhiteSpace(json))
        {
            try
            {
                return JsonSerializer.Deserialize<List<ScopeGroupOptions>>(json) ?? [];
            }
            catch (JsonException)
            {
                return [];
            }
        }

        return [];
    }

    private static void SaveScopeGroups(IDictionary<string, string> properties, List<ScopeGroupOptions> groups)
    {
        properties["AutoCert__ScopeGroupsJson"] = JsonSerializer.Serialize(groups);
    }
}
