namespace AutoCert.App.Providers;

// Parses the AzureDnsOptions/AzurePrivateDnsOptions "Zones" setting, which pins
// AzureDnsProvider/AzurePrivateDnsProvider to specific zones instead of listing every
// zone the identity can see in the configured subscription. This avoids relying on
// subscription-wide "list" RBAC (only per-zone "read" is needed) and eliminates the
// ambiguity of matching a requested domain name against whatever zones happen to be
// visible, which silently breaks if the zone lives in a different subscription than
// expected. Format: "resourceGroup/zoneName" or "subscriptionId/resourceGroup/zoneName"
// entries, comma- or newline-separated — the 2-part form defaults to the provider's own
// SubscriptionId (see AzureDnsProvider/AzurePrivateDnsProvider), the 3-part form pins an
// individual zone to a specific subscription regardless of the provider's own setting,
// so zones split across several subscriptions/resource groups can be pinned together.
internal static class AzureDnsZoneReference
{
    public static IReadOnlyList<(string? SubscriptionId, string ResourceGroup, string ZoneName)> Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return raw.Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                   .Select(entry => entry.Split('/'))
                   .Where(parts => parts.Length is 2 or 3 && parts.All(part => part.Length > 0))
                   .Select(parts => parts.Length == 3
                       ? (SubscriptionId: (string?)parts[0], ResourceGroup: parts[1], ZoneName: parts[2])
                       : (SubscriptionId: (string?)null, ResourceGroup: parts[0], ZoneName: parts[1]))
                   .ToArray();
    }
}
