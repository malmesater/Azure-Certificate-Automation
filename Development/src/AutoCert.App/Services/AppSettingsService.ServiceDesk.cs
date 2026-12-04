using AutoCert.App.Models;
using AutoCert.App.Options;
using AutoCert.App.Settings;

namespace AutoCert.App.Services;

public partial class AppSettingsService
{
    /// <summary>Applies the service desk (ServiceNow/Zammad) block of an <see cref="UpdateSettingsRequest"/> to the app settings being written.</summary>
    private static void ApplyServiceDeskSettings(UpdateSettingsRequest request, IDictionary<string, string> properties)
    {
        if (request.ServiceDesk is not null)
        {
            var serviceDesk = request.ServiceDesk;

            if (ServiceDeskOptionsExtensions.IsUnconfigured(serviceDesk.Provider))
            {
                properties.Remove("AutoCert__ServiceDesk__Provider");
                properties.Remove("AutoCert__ServiceDesk__BaseUrl");
                properties.Remove("AutoCert__ServiceDesk__Username");
                properties.Remove("AutoCert__ServiceDesk__Password");
                properties.Remove("AutoCert__ServiceDesk__ApiToken");
                properties.Remove("AutoCert__ServiceDesk__Group");
                properties.Remove("AutoCert__ServiceDesk__RequesterEmail");
                properties.Remove("AutoCert__ServiceDesk__Events");
            }
            else
            {
                var descriptor = ServiceDeskProviderCatalog.Find(serviceDesk.Provider)
                    ?? throw new ArgumentException($"Unknown service desk provider '{serviceDesk.Provider}'.", nameof(request));

                if (string.IsNullOrWhiteSpace(serviceDesk.BaseUrl) || !Uri.TryCreate(serviceDesk.BaseUrl, UriKind.Absolute, out _))
                {
                    throw new ArgumentException("A valid absolute base URL is required when a service desk provider is configured.", nameof(request));
                }

                if (serviceDesk.Events.Count == 0 || serviceDesk.Events.Any(name => !Enum.TryParse<WebhookEvents>(name, out _)))
                {
                    throw new ArgumentException("Service desk events contain an invalid value.", nameof(request));
                }

                // Credential rules come from the catalog rather than a branch per provider. Only
                // secret fields are checked, which is exactly what this path validated when the
                // two providers were hard-coded here — a blank one means "keep the existing value".
                var missingSecrets = descriptor.Fields
                    .Where(field => field.Required && field.IsSecret)
                    .Where(field => !HasLegacyServiceDeskValue(serviceDesk, properties, field.Name))
                    .Select(field => field.Label)
                    .ToArray();

                if (missingSecrets.Length > 0)
                {
                    throw new ArgumentException($"{string.Join(", ", missingSecrets)} is required for {descriptor.DisplayName}.", nameof(request));
                }

                if (descriptor.AnyOfRequiredFields.Count > 0
                    && !descriptor.AnyOfRequiredFields.Any(name => HasLegacyServiceDeskValue(serviceDesk, properties, name)))
                {
                    var labels = descriptor.AnyOfRequiredFields
                        .Select(name => descriptor.Fields.FirstOrDefault(field => field.Name == name)?.Label ?? name);

                    throw new ArgumentException($"{descriptor.DisplayName} requires at least one of: {string.Join(", ", labels)}.", nameof(request));
                }

                properties["AutoCert__ServiceDesk__Provider"] = serviceDesk.Provider;
                properties["AutoCert__ServiceDesk__BaseUrl"] = serviceDesk.BaseUrl;
                properties["AutoCert__ServiceDesk__Events"] = string.Join(",", serviceDesk.Events);

                if (!string.IsNullOrWhiteSpace(serviceDesk.Username))
                {
                    properties["AutoCert__ServiceDesk__Username"] = serviceDesk.Username;
                }
                else
                {
                    properties.Remove("AutoCert__ServiceDesk__Username");
                }

                // Blank secret fields on submit mean "keep the existing value" (same convention as
                // the webhook endpoint / EAB HMAC key).
                if (!string.IsNullOrWhiteSpace(serviceDesk.Password))
                {
                    properties["AutoCert__ServiceDesk__Password"] = serviceDesk.Password;
                }

                if (!string.IsNullOrWhiteSpace(serviceDesk.ApiToken))
                {
                    properties["AutoCert__ServiceDesk__ApiToken"] = serviceDesk.ApiToken;
                }

                if (!string.IsNullOrWhiteSpace(serviceDesk.Group))
                {
                    properties["AutoCert__ServiceDesk__Group"] = serviceDesk.Group;
                }
                else
                {
                    properties.Remove("AutoCert__ServiceDesk__Group");
                }

                if (!string.IsNullOrWhiteSpace(serviceDesk.RequesterEmail))
                {
                    properties["AutoCert__ServiceDesk__RequesterEmail"] = serviceDesk.RequesterEmail;
                }
                else
                {
                    properties.Remove("AutoCert__ServiceDesk__RequesterEmail");
                }
            }
        }
    }

    /// <summary>
    /// Whether a catalog field has a value on this legacy flat request — either submitted now, or
    /// already stored (a blank secret means "keep the existing one"). Maps the catalog's field
    /// names onto <see cref="ServiceDeskSettings"/>' fixed properties, which is only possible
    /// because this deprecated path serves the two providers that predate the catalog.
    /// </summary>
    private static bool HasLegacyServiceDeskValue(ServiceDeskSettings serviceDesk, IDictionary<string, string> properties, string fieldName)
    {
        var submitted = fieldName switch
        {
            "Username" => serviceDesk.Username,
            "Password" => serviceDesk.Password,
            "ApiToken" => serviceDesk.ApiToken,
            "Group" => serviceDesk.Group,
            "RequesterEmail" => serviceDesk.RequesterEmail,
            _ => null
        };

        return !string.IsNullOrWhiteSpace(submitted)
            || (properties.TryGetValue($"AutoCert__ServiceDesk__{fieldName}", out var stored) && !string.IsNullOrWhiteSpace(stored));
    }
}
