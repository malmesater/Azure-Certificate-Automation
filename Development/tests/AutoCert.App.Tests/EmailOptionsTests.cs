using AutoCert.App.Options;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class EmailOptionsTests
{
    [Fact]
    public void AddEmailOptions_WithNoSettings_DefaultsToProviderNone()
    {
        var options = BindOptions([]);

        Assert.Equal(EmailProvider.None, options.Provider);
        Assert.Null(options.AutomationOwnerEmail);
        Assert.Equal(587, options.SmtpPort);
        Assert.True(options.SmtpUseSsl);
        Assert.Equal(WebhookEvents.All, options.Events);
    }

    [Fact]
    public void AddEmailOptions_WithGraphProvider_BindsValues()
    {
        var options = BindOptions(new Dictionary<string, string?>
        {
            ["AutoCert:Email:Provider"] = "Graph",
            ["AutoCert:Email:AutomationOwnerEmail"] = "owner@example.com",
            ["AutoCert:Email:GraphSenderUserPrincipalName"] = "autocert@example.com",
            ["AutoCert:Email:Events"] = "Failed,CredentialRotationFailed"
        });

        Assert.Equal(EmailProvider.Graph, options.Provider);
        Assert.Equal("owner@example.com", options.AutomationOwnerEmail);
        Assert.Equal("autocert@example.com", options.GraphSenderUserPrincipalName);
        Assert.Equal(WebhookEvents.Failed | WebhookEvents.CredentialRotationFailed, options.Events);
    }

    [Fact]
    public void AddEmailOptions_WithGraphProviderButNoSenderMailbox_FailsValidation()
    {
        Assert.Throws<OptionsValidationException>(() => BindOptions(new Dictionary<string, string?>
        {
            ["AutoCert:Email:Provider"] = "Graph",
            ["AutoCert:Email:AutomationOwnerEmail"] = "owner@example.com"
        }));
    }

    [Fact]
    public void AddEmailOptions_WithSmtpProvider_BindsValues()
    {
        var options = BindOptions(new Dictionary<string, string?>
        {
            ["AutoCert:Email:Provider"] = "Smtp",
            ["AutoCert:Email:AutomationOwnerEmail"] = "owner@example.com",
            ["AutoCert:Email:SmtpHost"] = "smtp.example.com",
            ["AutoCert:Email:SmtpPort"] = "25",
            ["AutoCert:Email:SmtpUseSsl"] = "false",
            ["AutoCert:Email:SmtpUsername"] = "relay-user",
            ["AutoCert:Email:SmtpPassword"] = "hunter2",
            ["AutoCert:Email:SmtpFromAddress"] = "noreply@example.com"
        });

        Assert.Equal(EmailProvider.Smtp, options.Provider);
        Assert.Equal("smtp.example.com", options.SmtpHost);
        Assert.Equal(25, options.SmtpPort);
        Assert.False(options.SmtpUseSsl);
        Assert.Equal("relay-user", options.SmtpUsername);
        Assert.Equal("hunter2", options.SmtpPassword);
        Assert.Equal("noreply@example.com", options.SmtpFromAddress);
    }

    [Fact]
    public void AddEmailOptions_WithSmtpProviderButNoHost_FailsValidation()
    {
        Assert.Throws<OptionsValidationException>(() => BindOptions(new Dictionary<string, string?>
        {
            ["AutoCert:Email:Provider"] = "Smtp",
            ["AutoCert:Email:AutomationOwnerEmail"] = "owner@example.com"
        }));
    }

    [Fact]
    public void AddEmailOptions_WithProviderButNoAutomationOwnerEmail_FailsValidation()
    {
        Assert.Throws<OptionsValidationException>(() => BindOptions(new Dictionary<string, string?>
        {
            ["AutoCert:Email:Provider"] = "Smtp",
            ["AutoCert:Email:SmtpHost"] = "smtp.example.com"
        }));
    }

    private static EmailOptions BindOptions(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
        var services = new ServiceCollection();

        services.AddEmailOptions(configuration.GetSection("AutoCert:Email"));

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<EmailOptions>>().Value;
    }
}
