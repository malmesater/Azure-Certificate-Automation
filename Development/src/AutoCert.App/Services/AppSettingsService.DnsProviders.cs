using AutoCert.App.Models;
using AutoCert.App.Settings;

using Azure.Core;

namespace AutoCert.App.Services;

public partial class AppSettingsService
{
    /// <summary>
    /// Validates the DNS provider half of an <see cref="UpdateSettingsRequest"/> and resolves the
    /// descriptors the write below needs: the provider being upserted, and the one being removed.
    /// </summary>
    private static (DnsProviderDescriptor? Upsert, DnsProviderDescriptor? Remove) ResolveDnsProviderDescriptors(UpdateSettingsRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.DnsProviderRemove) && !string.IsNullOrWhiteSpace(request.DnsProviderType))
        {
            throw new ArgumentException("dnsProviderRemove and dnsProviderType are mutually exclusive.", nameof(request));
        }

        DnsProviderDescriptor? descriptor = null;

        if (!string.IsNullOrWhiteSpace(request.DnsProviderType))
        {
            descriptor = DnsProviderCatalog.Find(request.DnsProviderType) ?? throw new ArgumentException($"Unknown DNS provider '{request.DnsProviderType}'.", nameof(request));

            var missingRequired = descriptor.Fields
                .Where(field => field.Required)
                .Where(field => string.IsNullOrWhiteSpace(request.DnsProviderFields?.GetValueOrDefault(field.Name)))
                .Select(field => field.Name)
                .ToArray();

            if (missingRequired.Length > 0)
            {
                throw new ArgumentException($"Missing required field(s) for {descriptor.DisplayName}: {string.Join(", ", missingRequired)}.", nameof(request));
            }
        }

        DnsProviderDescriptor? removeDescriptor = null;

        if (!string.IsNullOrWhiteSpace(request.DnsProviderRemove))
        {
            removeDescriptor = DnsProviderCatalog.Find(request.DnsProviderRemove) ?? throw new ArgumentException($"Unknown DNS provider '{request.DnsProviderRemove}'.", nameof(request));
        }

        return (descriptor, removeDescriptor);
    }

    /// <summary>Applies a DNS provider upsert and/or removal to the app settings being written.</summary>
    private static void ApplyDnsProviderSettings(
        UpdateSettingsRequest request,
        IDictionary<string, string> properties,
        DnsProviderDescriptor? descriptor,
        DnsProviderDescriptor? removeDescriptor,
        ResourceIdentifier selfResourceId)
    {
        // Removing a configured provider just clears its own settings prefix — every other
        // provider's settings live under their own prefix, so this can never touch them.
        if (removeDescriptor is not null)
        {
            var prefix = $"AutoCert__{removeDescriptor.Key}__";

            foreach (var key in properties.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
            {
                properties.Remove(key);
            }
        }

        // Upserting one provider only ever writes/clears that provider's own prefix — other
        // already-configured providers are left untouched, so several can be kept side by side
        // (matching what the backend already runs concurrently — see Program.cs's
        // IEnumerable<IDnsProvider> registration and DnsZoneQueryService).
        if (descriptor is not null)
        {
            foreach (var field in descriptor.Fields)
            {
                var settingKey = $"AutoCert__{descriptor.Key}__{field.Name}";
                var submittedValue = request.DnsProviderFields?.GetValueOrDefault(field.Name);

                if (string.IsNullOrEmpty(submittedValue))
                {
                    // Blank secret fields mean "keep the existing value" so users are not forced
                    // to re-enter credentials every time they touch an unrelated field. Blank
                    // non-secret fields fall back to the field's default (or clear it).
                    if (field.IsSecret)
                    {
                        continue;
                    }

                    if (field.DefaultValue is not null)
                    {
                        properties[settingKey] = field.DefaultValue;
                    }
                    else
                    {
                        properties.Remove(settingKey);
                    }

                    continue;
                }

                properties[settingKey] = submittedValue;
            }

            // AzureDns/AzurePrivateDns default to this deployment's own subscription when left blank.
            if ((descriptor.Key is "AzureDns" or "AzurePrivateDns") && string.IsNullOrWhiteSpace(request.DnsProviderFields?.GetValueOrDefault("SubscriptionId")))
            {
                properties[$"AutoCert__{descriptor.Key}__SubscriptionId"] = selfResourceId.SubscriptionId ?? string.Empty;
            }
        }
    }
}
