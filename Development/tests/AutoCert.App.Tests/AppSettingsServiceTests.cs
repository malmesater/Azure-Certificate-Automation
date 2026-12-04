using AutoCert.App.Options;
using AutoCert.App.Services;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class AppSettingsServiceTests
{
    private static AutoCertOptions CreateOptions(ExternalAccountBindingOptions? eab = null) => new()
    {
        VaultBaseUrl = "https://example.vault.azure.net/",
        SelfResourceId = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg/providers/Microsoft.Web/sites/site",
        Endpoint = new Uri("https://acme.example.com/directory"),
        Contacts = "certificates@example.com",
        ExternalAccountBinding = eab
    };

    private static WebhookOptions CreateWebhookOptions(Uri? endpoint = null, WebhookEvents events = WebhookEvents.All, WebhookPayloadType payloadType = WebhookPayloadType.Auto) => new()
    {
        Endpoint = endpoint,
        Events = events,
        PayloadType = payloadType
    };

    private static ServiceDeskOptions CreateServiceDeskOptions(string? provider = null, Uri? baseUrl = null, WebhookEvents events = WebhookEvents.All) => new()
    {
        Provider = provider,
        BaseUrl = baseUrl,
        Events = events
    };

    private static EmailOptions CreateEmailOptions(EmailProvider provider = EmailProvider.None, string? automationOwnerEmail = null, WebhookEvents events = WebhookEvents.All) => new()
    {
        Provider = provider,
        AutomationOwnerEmail = automationOwnerEmail,
        Events = events
    };

    private static AppSettingsService CreateService(AutoCertOptions? options = null, WebhookOptions? webhookOptions = null, ServiceDeskOptions? serviceDeskOptions = null, EmailOptions? emailOptions = null) =>
        new(
            null!,
            Microsoft.Extensions.Options.Options.Create(options ?? CreateOptions()),
            Microsoft.Extensions.Options.Options.Create(webhookOptions ?? CreateWebhookOptions()),
            Microsoft.Extensions.Options.Options.Create(serviceDeskOptions ?? CreateServiceDeskOptions()),
            Microsoft.Extensions.Options.Options.Create(emailOptions ?? CreateEmailOptions()));

    // Previously asserted no accounts. The Settings page now shows the implicit EAB-less default
    // account instead of an empty list, which is what a Let's Encrypt-style CA actually issues
    // against — see AutoCertOptionsTests' EffectiveAccounts tests for the underlying change.
    [Fact]
    public void GetSnapshot_WithNoExternalAccountBinding_ReportsTheImplicitEablessDefaultAccount()
    {
        var service = CreateService();

        var snapshot = service.GetSnapshot();

        var account = Assert.Single(snapshot.Acme.Accounts);

        Assert.Equal("legacy", account.Id);
        Assert.True(account.IsDefault);
        Assert.Null(account.EabKeyId);
        Assert.False(account.EabHmacKeyConfigured);
    }

    [Fact]
    public void GetSnapshot_WithExternalAccountBinding_ReportsOneLegacyDefaultAccountButNeverTheHmacKey()
    {
        var eab = new ExternalAccountBindingOptions { KeyId = "kid-123", HmacKey = "super-secret", Algorithm = "HS384" };
        var service = CreateService(CreateOptions(eab));

        var snapshot = service.GetSnapshot();

        var account = Assert.Single(snapshot.Acme.Accounts);
        Assert.Equal("legacy", account.Id);
        Assert.True(account.IsDefault);
        Assert.Equal("kid-123", account.EabKeyId);
        Assert.Equal("HS384", account.EabAlgorithm);
        Assert.True(account.EabHmacKeyConfigured);
    }

    [Fact]
    public void GetSnapshot_WithNoWebhookEndpoint_ReportsNoTargets()
    {
        var service = CreateService(webhookOptions: CreateWebhookOptions());

        var snapshot = service.GetSnapshot();

        Assert.Empty(snapshot.Notifications.Targets);
    }

    [Fact]
    public void GetSnapshot_WithWebhookEndpoint_ReportsOneLegacyTargetWithEventsButNeverTheEndpoint()
    {
        var webhook = CreateWebhookOptions(new Uri("https://hooks.slack.com/services/x"), WebhookEvents.Completed | WebhookEvents.Failed, WebhookPayloadType.Slack);
        var service = CreateService(webhookOptions: webhook);

        var snapshot = service.GetSnapshot();

        var target = Assert.Single(snapshot.Notifications.Targets);
        Assert.Equal("legacy", target.Id);
        Assert.Equal("Slack", target.PayloadType);
        Assert.Equal(new[] { "Completed", "Failed" }, target.Events);
    }

    [Fact]
    public void GetSnapshot_WithNoServiceDeskProvider_ReportsProviderNoneAndNoSecretsConfigured()
    {
        var service = CreateService(serviceDeskOptions: CreateServiceDeskOptions());

        var snapshot = service.GetSnapshot();

        Assert.Equal("None", snapshot.ServiceDesk.Provider);
        Assert.Null(snapshot.ServiceDesk.BaseUrl);
        Assert.False(snapshot.ServiceDesk.PasswordConfigured);
        Assert.False(snapshot.ServiceDesk.ApiTokenConfigured);
    }

    [Fact]
    public void GetSnapshot_WithServiceDeskProvider_ReportsBaseUrlAndEventsButNeverSecrets()
    {
        var serviceDesk = new ServiceDeskOptions
        {
            Provider = "Zammad",
            BaseUrl = new Uri("https://zammad.example.com/"),
            ApiToken = "super-secret-token",
            Events = WebhookEvents.CredentialRotated | WebhookEvents.CredentialRotationFailed
        };
        var service = CreateService(serviceDeskOptions: serviceDesk);

        var snapshot = service.GetSnapshot();

        Assert.Equal("Zammad", snapshot.ServiceDesk.Provider);
        Assert.Equal("https://zammad.example.com/", snapshot.ServiceDesk.BaseUrl);
        Assert.True(snapshot.ServiceDesk.ApiTokenConfigured);
        Assert.Null(snapshot.ServiceDesk.ApiToken);
        Assert.Equal(new[] { "CredentialRotated", "CredentialRotationFailed" }, snapshot.ServiceDesk.Events);
    }

    [Fact]
    public void GetSnapshot_WithNoEmailProvider_ReportsProviderNoneAndNoSecretsConfigured()
    {
        var service = CreateService(emailOptions: CreateEmailOptions());

        var snapshot = service.GetSnapshot();

        Assert.Equal("None", snapshot.Email.Provider);
        Assert.Empty(snapshot.Email.RecipientGroups);
        Assert.False(snapshot.Email.SmtpPasswordConfigured);
    }

    [Fact]
    public void GetSnapshot_WithEmailProvider_ReportsOneLegacyRecipientGroupButNeverTheSmtpPassword()
    {
        var email = new EmailOptions
        {
            Provider = EmailProvider.Smtp,
            AutomationOwnerEmail = "owner@example.com",
            SmtpHost = "smtp.example.com",
            SmtpPassword = "super-secret",
            Events = WebhookEvents.CredentialRotated | WebhookEvents.CredentialRotationFailed
        };
        var service = CreateService(emailOptions: email);

        var snapshot = service.GetSnapshot();

        Assert.Equal("Smtp", snapshot.Email.Provider);
        Assert.Equal("smtp.example.com", snapshot.Email.SmtpHost);
        Assert.True(snapshot.Email.SmtpPasswordConfigured);
        Assert.Null(snapshot.Email.SmtpPassword);

        var group = Assert.Single(snapshot.Email.RecipientGroups);
        Assert.Equal("legacy", group.Id);
        Assert.Equal(new[] { "owner@example.com" }, group.Recipients);
        Assert.Equal(new[] { "CredentialRotated", "CredentialRotationFailed" }, group.Events);
    }

    [Fact]
    public void GetSnapshot_WithNoBranding_ReportsNoCustomLogo()
    {
        var service = CreateService();

        var snapshot = service.GetSnapshot();

        Assert.Null(snapshot.Branding.CustomLogoDataUri);
    }

    [Fact]
    public void GetSnapshot_WithCustomLogoConfigured_ReportsItBackVerbatim()
    {
        var options = CreateOptions();
        options.Branding = new BrandingOptions { CustomLogoDataUri = "data:image/svg+xml;base64,PHN2Zy8+" };
        var service = CreateService(options);

        var snapshot = service.GetSnapshot();

        Assert.Equal("data:image/svg+xml;base64,PHN2Zy8+", snapshot.Branding.CustomLogoDataUri);
    }
}
