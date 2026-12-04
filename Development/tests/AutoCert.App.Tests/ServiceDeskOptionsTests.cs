using AutoCert.App.Options;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class ServiceDeskOptionsTests
{
    [Fact]
    public void AddServiceDeskOptions_WithNoSettings_DefaultsToNoProvider()
    {
        var options = BindOptions([]);

        Assert.Null(options.Provider);
        Assert.Null(options.BaseUrl);
        Assert.Equal(WebhookEvents.All, options.Events);
    }

    [Fact]
    public void AddServiceDeskOptions_WithProviderAndBaseUrl_BindsValues()
    {
        var options = BindOptions(new Dictionary<string, string?>
        {
            ["AutoCert:ServiceDesk:Provider"] = "ServiceNow",
            ["AutoCert:ServiceDesk:BaseUrl"] = "https://yourinstance.service-now.com/",
            ["AutoCert:ServiceDesk:Username"] = "integration-user",
            ["AutoCert:ServiceDesk:Password"] = "hunter2",
            ["AutoCert:ServiceDesk:Events"] = "Failed,CredentialRotationFailed"
        });

        Assert.Equal("ServiceNow", options.Provider);
        Assert.Equal(new Uri("https://yourinstance.service-now.com/"), options.BaseUrl);
        Assert.Equal("integration-user", options.Username);
        Assert.Equal("hunter2", options.Password);
        Assert.Equal(WebhookEvents.Failed | WebhookEvents.CredentialRotationFailed, options.Events);
    }

    [Fact]
    public void AddServiceDeskOptions_WithProviderButNoBaseUrl_FailsValidation()
    {
        Assert.Throws<OptionsValidationException>(() => BindOptions(new Dictionary<string, string?>
        {
            ["AutoCert:ServiceDesk:Provider"] = "Zammad"
        }));
    }

    [Fact]
    public void AddServiceDeskOptions_WithRelativeBaseUrl_FailsValidation()
    {
        Assert.Throws<OptionsValidationException>(() => BindOptions(new Dictionary<string, string?>
        {
            ["AutoCert:ServiceDesk:Provider"] = "Zammad",
            ["AutoCert:ServiceDesk:BaseUrl"] = "not-a-url"
        }));
    }

    // Phase 44 Part B — the structured target list, and the legacy fallback that keeps every
    // pre-Phase-44 deployment working without being reconfigured.

    [Fact]
    public void EffectiveTargets_WithLegacyScalarSettings_SynthesizesOneTargetWithTheCredentialsMapped()
    {
        var options = BindOptions(new Dictionary<string, string?>
        {
            ["AutoCert:ServiceDesk:Provider"] = "Zammad",
            ["AutoCert:ServiceDesk:BaseUrl"] = "https://legacy.example.com/",
            ["AutoCert:ServiceDesk:ApiToken"] = "legacy-token",
            ["AutoCert:ServiceDesk:Username"] = "svc",
            ["AutoCert:ServiceDesk:Group"] = "Certificates",
            ["AutoCert:ServiceDesk:Events"] = "Failed"
        });

        var target = Assert.Single(options.EffectiveTargets);

        Assert.Equal("legacy", target.Id);
        Assert.Equal("Zammad", target.ProviderKey);
        Assert.Equal(new Uri("https://legacy.example.com/"), target.BaseUrl);
        Assert.Equal(WebhookEvents.Failed, target.Events);
        Assert.Equal("svc", target.Fields["Username"]);
        Assert.Equal("Certificates", target.Fields["Group"]);
        Assert.Equal("legacy-token", target.Secrets["ApiToken"]);
    }

    [Fact]
    public void EffectiveTargets_WithNoServiceDeskConfigured_IsEmpty()
    {
        Assert.Empty(BindOptions([]).EffectiveTargets);
    }

    [Fact]
    public void AddServiceDeskOptions_WithTargetsJson_BindsTargetsAndReattachesTheirSecrets()
    {
        var options = BindOptions(new Dictionary<string, string?>
        {
            ["AutoCert:ServiceDesk:TargetsJson"] =
                """
                [
                  { "Id": "a", "ProviderKey": "Zammad", "BaseUrl": "https://desk.example.com/", "Events": 2, "Label": "Zammad — failures", "Fields": { "Group": "Certificates" } },
                  { "Id": "b", "ProviderKey": "ServiceNow", "BaseUrl": "https://now.example.com/", "Events": 31, "Fields": { "Username": "svc" } }
                ]
                """,
            // Credentials live one per app setting under the target's own prefix, never in the blob.
            ["AutoCert:ServiceDesk:a:ApiToken"] = "zammad-token",
            ["AutoCert:ServiceDesk:b:Password"] = "now-password"
        });

        Assert.Equal(2, options.Targets.Count);

        var zammad = options.EffectiveTargets.Single(target => target.Id == "a");

        Assert.Equal("Zammad — failures", zammad.Label);
        Assert.Equal(WebhookEvents.Failed, zammad.Events);
        Assert.Equal("Certificates", zammad.Fields["Group"]);
        Assert.Equal("zammad-token", zammad.Secrets["ApiToken"]);

        Assert.Equal("now-password", options.EffectiveTargets.Single(target => target.Id == "b").Secrets["Password"]);
    }

    [Fact]
    public void EffectiveTargets_WithBothTargetsAndLegacySettings_PrefersTheTargets()
    {
        var options = BindOptions(new Dictionary<string, string?>
        {
            ["AutoCert:ServiceDesk:Provider"] = "Zammad",
            ["AutoCert:ServiceDesk:BaseUrl"] = "https://legacy.example.com/",
            ["AutoCert:ServiceDesk:TargetsJson"] =
                """[{ "Id": "a", "ProviderKey": "ServiceNow", "BaseUrl": "https://now.example.com/", "Events": 31 }]"""
        });

        var target = Assert.Single(options.EffectiveTargets);

        Assert.Equal("a", target.Id);
        Assert.Equal("ServiceNow", target.ProviderKey);
    }

    [Fact]
    public void AddServiceDeskOptions_WithMalformedTargetsJson_FallsBackToNoTargets()
    {
        var options = BindOptions(new Dictionary<string, string?>
        {
            ["AutoCert:ServiceDesk:TargetsJson"] = "{ not json"
        });

        Assert.Empty(options.Targets);
    }

    [Fact]
    public void AddServiceDeskOptions_WithUnknownProviderKeyInATarget_FailsValidation()
    {
        Assert.Throws<OptionsValidationException>(() => BindOptions(new Dictionary<string, string?>
        {
            ["AutoCert:ServiceDesk:TargetsJson"] =
                """[{ "Id": "a", "ProviderKey": "NotAProvider", "BaseUrl": "https://desk.example.com/", "Events": 31 }]"""
        }));
    }

    private static ServiceDeskOptions BindOptions(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
        var services = new ServiceCollection();

        services.AddServiceDeskOptions(configuration.GetSection("AutoCert:ServiceDesk"));

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<ServiceDeskOptions>>().Value;
    }
}
