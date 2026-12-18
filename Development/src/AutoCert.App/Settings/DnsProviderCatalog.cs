using AutoCert.App.Models;

namespace AutoCert.App.Settings;

// Field metadata for every IDnsProvider implementation's Options class (see
// AutoCert.App.Options). Keys match both the AutoCertOptions
// property names and the AutoCert__<Key>__<Field> app setting prefix
// used by deploy/bot/azuredeploy.bicep, so a selection here maps 1:1 onto
// application settings.
public static class DnsProviderCatalog
{
    public static readonly IReadOnlyList<DnsProviderDescriptor> All =
    [
        new()
        {
            Key = "Akamai",
            DisplayName = "Akamai Edge DNS",
            Fields =
            [
                Field("Host", "Host", required: true),
                Field("ClientToken", "Client token", required: true, isSecret: true),
                Field("ClientSecret", "Client secret", required: true, isSecret: true),
                Field("AccessToken", "Access token", required: true, isSecret: true)
            ]
        },
        new()
        {
            Key = "AzureDns",
            DisplayName = "Azure DNS",
            Fields =
            [
                Field("SubscriptionId", "Subscription ID", helpText: "Leave blank to use this deployment's subscription."),
                Field("ManagedIdentityClientId", "Managed identity client ID (optional)"),
                Field("Zones", "DNS zone(s) (optional)", isZoneList: true, helpText: "Pin to specific zone(s) instead of listing every zone in the subscription above. Recommended: avoids picking up the wrong zone if more than one exists, and only needs read access to the listed zone(s) rather than subscription-wide list permission. Each zone can optionally use its own subscription, for zones split across several subscriptions/resource groups.")
            ]
        },
        new()
        {
            Key = "AzurePrivateDns",
            DisplayName = "Azure Private DNS",
            Fields =
            [
                Field("SubscriptionId", "Subscription ID", helpText: "Leave blank to use this deployment's subscription."),
                Field("ManagedIdentityClientId", "Managed identity client ID (optional)"),
                Field("Zones", "DNS zone(s) (optional)", isZoneList: true, helpText: "Pin to specific zone(s) instead of listing every zone in the subscription above. Recommended: avoids picking up the wrong zone if more than one exists, and only needs read access to the listed zone(s) rather than subscription-wide list permission. Each zone can optionally use its own subscription, for zones split across several subscriptions/resource groups.")
            ]
        },
        new()
        {
            Key = "Cloudflare",
            DisplayName = "Cloudflare",
            Fields =
            [
                Field("ApiToken", "API token", required: true, isSecret: true)
            ]
        },
        new()
        {
            Key = "CustomDns",
            DisplayName = "Custom DNS (webhook)",
            Fields =
            [
                Field("Endpoint", "Endpoint URL", required: true),
                Field("ApiKey", "API key", required: true, isSecret: true),
                Field("ApiKeyHeaderName", "API key header name", defaultValue: "X-Api-Key"),
                Field("PropagationSeconds", "Propagation wait (seconds)", defaultValue: "180")
            ]
        },
        new()
        {
            Key = "DnsMadeEasy",
            DisplayName = "DNS Made Easy",
            Fields =
            [
                Field("ApiKey", "API key", required: true, isSecret: true),
                Field("SecretKey", "Secret key", required: true, isSecret: true)
            ]
        },
        new()
        {
            Key = "GandiLiveDns",
            DisplayName = "Gandi LiveDNS",
            Fields =
            [
                Field("ApiKey", "Personal access token", required: true, isSecret: true, helpText: "A Gandi personal access token (PAT) allowed to manage the domains' technical configuration (LiveDNS). Gandi's older API keys are deprecated and are not accepted here.")
            ]
        },
        new()
        {
            Key = "GoDaddy",
            DisplayName = "GoDaddy",
            Fields =
            [
                Field("ApiKey", "API key", required: true, isSecret: true, helpText: "A production key (not OTE) from developer.godaddy.com. GoDaddy only grants DNS API access to accounts that meet its eligibility rules; otherwise every call fails with 403 ACCESS_DENIED."),
                Field("ApiSecret", "API secret", required: true, isSecret: true)
            ]
        },
        new()
        {
            Key = "GoogleDns",
            DisplayName = "Google Cloud DNS",
            Fields =
            [
                Field("ProjectId", "Project ID", required: true),
                Field("KeyFile64", "Service account key (base64, optional)", isSecret: true, helpText: "Leave blank to use a managed identity / workload identity federation instead."),
                Field("ServiceAccount", "Service account e-mail (optional)"),
                Field("PoolProvider", "Workload identity pool provider (optional)"),
                Field("ManagedIdentityClientId", "Managed identity client ID (optional)")
            ]
        },
        new()
        {
            Key = "IonosDns",
            DisplayName = "IONOS",
            Fields =
            [
                Field("ApiKey", "API key", required: true, isSecret: true, helpText: "Public prefix and secret joined by a dot: prefix.secret.")
            ]
        },
        new()
        {
            Key = "Ovh",
            DisplayName = "OVH",
            Fields =
            [
                Field("Endpoint", "API endpoint", defaultValue: "https://eu.api.ovh.com/1.0/"),
                Field("ApplicationKey", "Application key", required: true, isSecret: true),
                Field("ApplicationSecret", "Application secret", required: true, isSecret: true),
                Field("ConsumerKey", "Consumer key", required: true, isSecret: true)
            ]
        },
        new()
        {
            Key = "PowerDns",
            DisplayName = "PowerDNS",
            Fields =
            [
                Field("Endpoint", "Endpoint URL", required: true, helpText: "The PowerDNS API URL, e.g. https://powerdns.example.com:8081 or https://powerdns.example.com:8081/api/v1; /api/v1 is added when only the server is given."),
                Field("ApiKey", "API key", required: true, isSecret: true),
                Field("ServerId", "Server ID", defaultValue: "localhost")
            ]
        },
        new()
        {
            Key = "Regfish",
            DisplayName = "Regfish",
            Fields =
            [
                Field("ApiKey", "API key", required: true, isSecret: true)
            ]
        },
        new()
        {
            Key = "Route53",
            DisplayName = "AWS Route 53",
            Fields =
            [
                Field("RoleArn", "IAM role ARN (optional)", helpText: "Use either a role ARN + managed identity, or a static access/secret key pair below."),
                Field("ManagedIdentityClientId", "Managed identity client ID (optional)"),
                Field("AccessKey", "Access key (optional)", isSecret: true),
                Field("SecretKey", "Secret key (optional)", isSecret: true)
            ]
        },
        new()
        {
            Key = "TransIp",
            DisplayName = "TransIP",
            Fields =
            [
                Field("CustomerName", "Customer name", required: true),
                Field("PrivateKeyName", "Private key name", required: true, helpText: "Name of the key stored in this bot's Key Vault, not the key material itself.")
            ]
        },
        new()
        {
            Key = "UnitedDomains",
            DisplayName = "United Domains",
            Fields =
            [
                Field("ApiKey", "API key", required: true, isSecret: true, helpText: "Public prefix and secret joined by a dot: prefix.secret. The DNS API must be booked for the account first.")
            ]
        }
    ];

    public static DnsProviderDescriptor? Find(string key) =>
        All.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));

    private static DnsProviderFieldDescriptor Field(string name, string label, bool required = false, bool isSecret = false, string? defaultValue = null, string? helpText = null, bool isZoneList = false) =>
        new()
        {
            Name = name,
            Label = label,
            Required = required,
            IsSecret = isSecret,
            DefaultValue = defaultValue,
            HelpText = helpText,
            IsZoneList = isZoneList
        };
}
