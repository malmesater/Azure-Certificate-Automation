using AutoCert.App.Infrastructure;
using System.Reflection;

using AutoCert.App.Models;
using AutoCert.App.Options;
using AutoCert.App.Settings;

namespace AutoCert.App.Services;

public partial class AppSettingsService
{
    public SettingsSnapshot GetSnapshot()
    {
        var current = options.Value;
        var webhook = webhookOptions.Value;
        var serviceDesk = serviceDeskOptions.Value;
        var email = emailOptions.Value;

        var configuredProviders = DnsProviderCatalog.All
            .Where(descriptor => GetProviderOptionsObject(current, descriptor.Key) is not null)
            .Select(descriptor => new ConfiguredDnsProvider
            {
                Key = descriptor.Key,
                DisplayName = descriptor.DisplayName,
                Fields = BuildFieldValues(descriptor, GetProviderOptionsObject(current, descriptor.Key))
            })
            .ToArray();

        return new SettingsSnapshot
        {
            Acme = new AcmeSettings
            {
                Endpoint = current.Endpoint?.ToString() ?? string.Empty,
                Contacts = current.Contacts ?? string.Empty,
                Accounts = current.EffectiveAccounts.Select(account => new AcmeAccountSummary
                {
                    Id = account.Id,
                    Name = account.Name,
                    EabKeyId = account.KeyId,
                    EabHmacKeyConfigured = !string.IsNullOrEmpty(account.HmacKey),
                    EabAlgorithm = account.Algorithm,
                    IsDefault = account.IsDefault
                }).ToArray(),
                DefaultKeyType = current.DefaultKeyType,
                DefaultKeySize = current.DefaultKeySize,
                DefaultKeyCurveName = current.DefaultKeyCurveName
            },
            Notifications = new NotificationSettings
            {
                Targets = webhook.EffectiveTargets.Select(target => new WebhookTargetSummary
                {
                    Id = target.Id,
                    Label = target.Label,
                    Events = SplitEvents(target.Events),
                    PayloadType = target.PayloadType.ToString()
                }).ToArray()
            },
            ServiceDesk = new ServiceDeskSettings
            {
                Provider = serviceDesk.Provider ?? "None",
                BaseUrl = serviceDesk.BaseUrl?.ToString(),
                Username = serviceDesk.Username,
                PasswordConfigured = !string.IsNullOrEmpty(serviceDesk.Password),
                ApiTokenConfigured = !string.IsNullOrEmpty(serviceDesk.ApiToken),
                Group = serviceDesk.Group,
                RequesterEmail = serviceDesk.RequesterEmail,
                Events = SplitEvents(serviceDesk.Events),
                Targets = serviceDesk.EffectiveTargets.Select(BuildServiceDeskTargetSummary).ToArray()
            },
            Email = new EmailSettings
            {
                Provider = email.Provider.ToString(),
                GraphSenderUserPrincipalName = email.GraphSenderUserPrincipalName,
                SmtpHost = email.SmtpHost,
                SmtpPort = email.SmtpPort,
                SmtpUseSsl = email.SmtpUseSsl,
                SmtpUsername = email.SmtpUsername,
                SmtpPasswordConfigured = !string.IsNullOrEmpty(email.SmtpPassword),
                SmtpFromAddress = email.SmtpFromAddress,
                RecipientGroups = email.EffectiveRecipientGroups.Select(group => new EmailRecipientGroupSummary
                {
                    Id = group.Id,
                    Label = group.Label,
                    Recipients = group.Recipients,
                    Events = SplitEvents(group.Events)
                }).ToArray()
            },
            ConfiguredDnsProviders = configuredProviders,
            Version = Constants.ApplicationVersion,
            Branding = new BrandingSettings
            {
                CustomLogoDataUri = current.Branding?.CustomLogoDataUri
            },
            ScopeGroups = current.ScopeGroups.Select(group => new ScopeGroupSummary
            {
                Id = group.Id,
                ScopeName = group.ScopeName,
                EntraGroupObjectId = group.EntraGroupObjectId,
                DisplayName = group.DisplayName
            }).ToArray()
        };
    }


    /// <summary>
    /// Projects one configured target for the web UI. Secret fields come back as a "has a value"
    /// flag with no value — the same convention <see cref="BuildFieldValues"/> uses for DNS
    /// provider credentials.
    /// </summary>
    private static ServiceDeskTargetSummary BuildServiceDeskTargetSummary(ServiceDeskTarget target)
    {
        var descriptor = ServiceDeskProviderCatalog.Find(target.ProviderKey);

        return new ServiceDeskTargetSummary
        {
            Id = target.Id,
            ProviderKey = target.ProviderKey,
            DisplayName = descriptor?.DisplayName ?? target.ProviderKey,
            BaseUrl = target.BaseUrl.ToString(),
            Label = target.Label,
            Events = SplitEvents(target.Events),
            Fields = (descriptor?.Fields ?? []).Select(field => new ProviderFieldValue
            {
                Name = field.Name,
                IsSecret = field.IsSecret,
                Value = field.IsSecret ? null : target.Fields.GetValueOrDefault(field.Name),
                HasValue = field.IsSecret
                    ? target.Secrets.ContainsKey(field.Name)
                    : !string.IsNullOrEmpty(target.Fields.GetValueOrDefault(field.Name))
            }).ToArray()
        };
    }

    private static IReadOnlyList<DnsProviderFieldValue> BuildFieldValues(DnsProviderDescriptor descriptor, object? providerOptions)
    {
        if (providerOptions is null)
        {
            return [];
        }

        var type = providerOptions.GetType();

        return descriptor.Fields.Select(field =>
        {
            var property = type.GetProperty(field.Name, BindingFlags.Public | BindingFlags.Instance);
            var rawValue = property?.GetValue(providerOptions)?.ToString();
            var hasValue = !string.IsNullOrEmpty(rawValue);

            return new DnsProviderFieldValue
            {
                Name = field.Name,
                Value = field.IsSecret ? null : rawValue,
                HasValue = hasValue,
                IsSecret = field.IsSecret
            };
        }).ToArray();
    }


    private static object? GetProviderOptionsObject(AutoCertOptions options, string providerKey) =>
        typeof(AutoCertOptions).GetProperty(providerKey, BindingFlags.Public | BindingFlags.Instance)?.GetValue(options);


    private static IReadOnlyList<string> SplitEvents(WebhookEvents events) =>
        Enum.GetValues<WebhookEvents>()
            .Where(value => value is not (WebhookEvents.None or WebhookEvents.All) && events.HasFlag(value))
            .Select(value => value.ToString())
            .ToArray();

}
