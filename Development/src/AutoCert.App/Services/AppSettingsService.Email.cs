using System.Globalization;

using AutoCert.App.Models;
using AutoCert.App.Options;

namespace AutoCert.App.Services;

public partial class AppSettingsService
{
    /// <summary>Applies the email/SMTP block of an <see cref="UpdateSettingsRequest"/> to the app settings being written.</summary>
    private static void ApplyEmailSettings(UpdateSettingsRequest request, IDictionary<string, string> properties)
    {
        if (request.Email is not null)
        {
            var email = request.Email;

            if (!Enum.TryParse<EmailProvider>(email.Provider, out var emailProvider))
            {
                throw new ArgumentException($"Unknown email provider '{email.Provider}'.", nameof(request));
            }

            if (emailProvider == EmailProvider.None)
            {
                properties.Remove("AutoCert__Email__Provider");
                properties.Remove("AutoCert__Email__GraphSenderUserPrincipalName");
                properties.Remove("AutoCert__Email__SmtpHost");
                properties.Remove("AutoCert__Email__SmtpPort");
                properties.Remove("AutoCert__Email__SmtpUseSsl");
                properties.Remove("AutoCert__Email__SmtpUsername");
                properties.Remove("AutoCert__Email__SmtpPassword");
                properties.Remove("AutoCert__Email__SmtpFromAddress");
            }
            else
            {
                // Enabling a provider with zero recipient groups configured would make
                // EmailOptionsExtensions' startup validation fail on the restart this save
                // triggers, which would break the whole Settings page (IOptions<EmailOptions>.Value
                // throws wherever it's first touched) — refuse it here instead, before saving.
                if (LoadEmailRecipientGroups(properties).Count == 0)
                {
                    throw new ArgumentException("Add at least one recipient group before enabling an e-mail provider.", nameof(request));
                }

                if (emailProvider == EmailProvider.Graph && string.IsNullOrWhiteSpace(email.GraphSenderUserPrincipalName))
                {
                    throw new ArgumentException("A Graph sender mailbox (user principal name) is required when the e-mail provider is Graph.", nameof(request));
                }

                var hasExistingSmtpPassword = !string.IsNullOrWhiteSpace(properties.TryGetValue("AutoCert__Email__SmtpPassword", out var existingSmtpPassword) ? existingSmtpPassword : null);

                if (emailProvider == EmailProvider.Smtp)
                {
                    if (string.IsNullOrWhiteSpace(email.SmtpHost))
                    {
                        throw new ArgumentException("An SMTP host is required when the e-mail provider is Smtp.", nameof(request));
                    }

                    if (!string.IsNullOrWhiteSpace(email.SmtpUsername) && string.IsNullOrWhiteSpace(email.SmtpPassword) && !hasExistingSmtpPassword)
                    {
                        throw new ArgumentException("An SMTP password is required when an SMTP username is configured.", nameof(request));
                    }
                }

                properties["AutoCert__Email__Provider"] = email.Provider;

                if (!string.IsNullOrWhiteSpace(email.GraphSenderUserPrincipalName))
                {
                    properties["AutoCert__Email__GraphSenderUserPrincipalName"] = email.GraphSenderUserPrincipalName;
                }
                else
                {
                    properties.Remove("AutoCert__Email__GraphSenderUserPrincipalName");
                }

                if (!string.IsNullOrWhiteSpace(email.SmtpHost))
                {
                    properties["AutoCert__Email__SmtpHost"] = email.SmtpHost;
                    properties["AutoCert__Email__SmtpPort"] = email.SmtpPort.ToString(CultureInfo.InvariantCulture);
                    properties["AutoCert__Email__SmtpUseSsl"] = email.SmtpUseSsl.ToString();
                }
                else
                {
                    properties.Remove("AutoCert__Email__SmtpHost");
                    properties.Remove("AutoCert__Email__SmtpPort");
                    properties.Remove("AutoCert__Email__SmtpUseSsl");
                }

                if (!string.IsNullOrWhiteSpace(email.SmtpUsername))
                {
                    properties["AutoCert__Email__SmtpUsername"] = email.SmtpUsername;
                }
                else
                {
                    properties.Remove("AutoCert__Email__SmtpUsername");
                }

                // Blank secret field on submit means "keep the existing value" (same convention as
                // the webhook endpoint / EAB HMAC key / service desk password).
                if (!string.IsNullOrWhiteSpace(email.SmtpPassword))
                {
                    properties["AutoCert__Email__SmtpPassword"] = email.SmtpPassword;
                }

                if (!string.IsNullOrWhiteSpace(email.SmtpFromAddress))
                {
                    properties["AutoCert__Email__SmtpFromAddress"] = email.SmtpFromAddress;
                }
                else
                {
                    properties.Remove("AutoCert__Email__SmtpFromAddress");
                }
            }
        }
    }
}
