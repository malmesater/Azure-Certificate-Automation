using System.Text.Json;

using AutoCert.App.Models;
using AutoCert.App.Options;
using AutoCert.App.Services;

using Xunit;

namespace AutoCert.App.Tests;

/// <summary>
/// Phase 44 Part B: several service desk targets side by side, each with its own provider,
/// credentials and event mask, plus the in-place migration of a legacy single-provider deployment.
/// </summary>
public sealed class ServiceDeskTargetsTests
{
    private const string TargetsJsonKey = "AutoCert__ServiceDesk__TargetsJson";

    [Fact]
    public void ApplyServiceDeskTargets_WithNewTarget_WritesNonSecretFieldsIntoTheTargetListAndSecretsIntoTheirOwnSettings()
    {
        var properties = new Dictionary<string, string>();

        AppSettingsService.ApplyServiceDeskTargets(Upsert("zammad1", "Zammad", "https://desk.example.com/", fields: new()
        {
            ["ApiToken"] = "token-value",
            ["Group"] = "Certificates",
            ["RequesterEmail"] = "automation@example.com"
        }), properties);

        var target = Assert.Single(Deserialize(properties));

        Assert.Equal("Zammad", target.ProviderKey);
        Assert.Equal(new Uri("https://desk.example.com/"), target.BaseUrl);
        Assert.Equal("Certificates", target.Fields["Group"]);
        Assert.Equal("automation@example.com", target.Fields["RequesterEmail"]);

        // The credential must not be in the serialized blob — it gets its own app setting so it
        // stays swappable for a Key Vault reference.
        Assert.DoesNotContain("token-value", properties[TargetsJsonKey], StringComparison.Ordinal);
        Assert.Equal("token-value", properties["AutoCert__ServiceDesk__zammad1__ApiToken"]);
    }

    [Theory]
    [InlineData("49c0452c-715f-46cd-bf05-49a587d83685")]
    [InlineData("has space")]
    [InlineData("dot.ted")]
    public void ApplyServiceDeskTargets_WithAnIdThatIsNotAValidAppSettingName_IsRejectedAsABadRequest(string id)
    {
        // A hyphenated GUID used to reach ARM as an app setting name and come back as a 500
        // ("AppSetting with name ... is not allowed").
        var properties = new Dictionary<string, string>();

        Assert.Throws<ArgumentException>(() => AppSettingsService.ApplyServiceDeskTargets(
            Upsert(id, "Zammad", "https://desk.example.com/", fields: new() { ["ApiToken"] = "token-value" }), properties));

        Assert.Empty(properties);
    }

    [Fact]
    public void ApplyServiceDeskTargets_WithSeveralTargets_KeepsThemSideBySide()
    {
        var properties = new Dictionary<string, string>();

        AppSettingsService.ApplyServiceDeskTargets(Upsert("a", "Zammad", "https://zammad.example.com/", fields: new() { ["ApiToken"] = "zammad-token" }), properties);
        AppSettingsService.ApplyServiceDeskTargets(
            Upsert("b", "ServiceNow", "https://now.example.com/", events: ["Failed"], fields: new() { ["Username"] = "svc", ["Password"] = "now-password" }),
            properties);

        var targets = Deserialize(properties);

        Assert.Equal(2, targets.Count);
        Assert.Equal(WebhookEvents.All, targets.Single(target => target.Id == "a").Events);
        Assert.Equal(WebhookEvents.Failed, targets.Single(target => target.Id == "b").Events);
        Assert.Equal("zammad-token", properties["AutoCert__ServiceDesk__a__ApiToken"]);
        Assert.Equal("now-password", properties["AutoCert__ServiceDesk__b__Password"]);
    }

    [Fact]
    public void ApplyServiceDeskTargets_WithBlankSecretOnEdit_KeepsTheExistingCredential()
    {
        var properties = new Dictionary<string, string>();

        AppSettingsService.ApplyServiceDeskTargets(Upsert("a", "Zammad", "https://desk.example.com/", fields: new() { ["ApiToken"] = "original" }), properties);

        // Editing an unrelated field with the secret left blank must not clear the credential.
        AppSettingsService.ApplyServiceDeskTargets(Upsert("a", "Zammad", baseUrl: null, fields: new() { ["Group"] = "Renamed" }), properties);

        Assert.Equal("original", properties["AutoCert__ServiceDesk__a__ApiToken"]);
        Assert.Equal("Renamed", Assert.Single(Deserialize(properties)).Fields["Group"]);
        Assert.Equal(new Uri("https://desk.example.com/"), Assert.Single(Deserialize(properties)).BaseUrl);
    }

    [Fact]
    public void ApplyServiceDeskTargets_WithRemove_ClearsTheTargetAndItsCredentials()
    {
        var properties = new Dictionary<string, string>();

        AppSettingsService.ApplyServiceDeskTargets(Upsert("a", "Zammad", "https://desk.example.com/", fields: new() { ["ApiToken"] = "token" }), properties);
        AppSettingsService.ApplyServiceDeskTargets(Upsert("b", "ServiceNow", "https://now.example.com/", fields: new() { ["Username"] = "svc", ["Password"] = "pw" }), properties);

        AppSettingsService.ApplyServiceDeskTargets(new UpdateSettingsRequest { ServiceDeskTargetRemove = "a" }, properties);

        Assert.Equal("b", Assert.Single(Deserialize(properties)).Id);
        Assert.False(properties.ContainsKey("AutoCert__ServiceDesk__a__ApiToken"));
        Assert.Equal("pw", properties["AutoCert__ServiceDesk__b__Password"]);
    }

    [Fact]
    public void ApplyServiceDeskTargets_WhenProviderChanges_DropsThePreviousProvidersCredentials()
    {
        var properties = new Dictionary<string, string>();

        AppSettingsService.ApplyServiceDeskTargets(Upsert("a", "Zammad", "https://desk.example.com/", fields: new() { ["ApiToken"] = "zammad-token" }), properties);

        AppSettingsService.ApplyServiceDeskTargets(
            Upsert("a", "ServiceNow", "https://now.example.com/", fields: new() { ["Username"] = "svc", ["Password"] = "now-password" }),
            properties);

        Assert.False(properties.ContainsKey("AutoCert__ServiceDesk__a__ApiToken"));
        Assert.Equal("now-password", properties["AutoCert__ServiceDesk__a__Password"]);
    }

    [Fact]
    public void ApplyServiceDeskTargets_WithLegacySettings_MigratesThemIntoTheTargetList()
    {
        var properties = new Dictionary<string, string>
        {
            ["AutoCert__ServiceDesk__Provider"] = "Zammad",
            ["AutoCert__ServiceDesk__BaseUrl"] = "https://legacy.example.com/",
            ["AutoCert__ServiceDesk__ApiToken"] = "legacy-token",
            ["AutoCert__ServiceDesk__Group"] = "Legacy group",
            ["AutoCert__ServiceDesk__Events"] = "Failed"
        };

        // Adding an unrelated second target is what triggers the migration.
        AppSettingsService.ApplyServiceDeskTargets(Upsert("new", "ServiceNow", "https://now.example.com/", fields: new() { ["Username"] = "svc", ["Password"] = "pw" }), properties);

        var targets = Deserialize(properties);
        var migrated = targets.Single(target => target.Id == "legacy");

        Assert.Equal("Zammad", migrated.ProviderKey);
        Assert.Equal(new Uri("https://legacy.example.com/"), migrated.BaseUrl);
        Assert.Equal(WebhookEvents.Failed, migrated.Events);
        Assert.Equal("Legacy group", migrated.Fields["Group"]);

        // The credential moves to the target's own key, and the legacy flat keys are cleared so
        // they can't shadow the structured list.
        Assert.Equal("legacy-token", properties["AutoCert__ServiceDesk__legacy__ApiToken"]);
        Assert.False(properties.ContainsKey("AutoCert__ServiceDesk__ApiToken"));
        Assert.False(properties.ContainsKey("AutoCert__ServiceDesk__Provider"));
        Assert.False(properties.ContainsKey("AutoCert__ServiceDesk__BaseUrl"));
    }

    [Fact]
    public void ApplyServiceDeskTargets_WithUnknownProvider_Throws()
    {
        var properties = new Dictionary<string, string>();

        Assert.Throws<ArgumentException>(() => AppSettingsService.ApplyServiceDeskTargets(Upsert("a", "NotAProvider", "https://desk.example.com/"), properties));
    }

    [Fact]
    public void ApplyServiceDeskTargets_WithMissingRequiredField_Throws()
    {
        var properties = new Dictionary<string, string>();

        // ServiceNow requires both a username and a password.
        Assert.Throws<ArgumentException>(() =>
            AppSettingsService.ApplyServiceDeskTargets(Upsert("a", "ServiceNow", "https://now.example.com/", fields: new() { ["Username"] = "svc" }), properties));
    }

    [Fact]
    public void ApplyServiceDeskTargets_WithNeitherZammadCredential_Throws()
    {
        var properties = new Dictionary<string, string>();

        // Zammad takes either an API token or a password — neither is required on its own, but one
        // of them has to be there (the descriptor's AnyOfRequiredFields).
        Assert.Throws<ArgumentException>(() =>
            AppSettingsService.ApplyServiceDeskTargets(Upsert("a", "Zammad", "https://desk.example.com/", fields: new() { ["Username"] = "svc" }), properties));
    }

    [Fact]
    public void ApplyServiceDeskTargets_WithUpsertAndRemoveTogether_Throws()
    {
        var request = Upsert("a", "Zammad", "https://desk.example.com/", fields: new() { ["ApiToken"] = "token" });
        request.ServiceDeskTargetRemove = "b";

        Assert.Throws<ArgumentException>(() => AppSettingsService.ApplyServiceDeskTargets(request, new Dictionary<string, string>()));
    }

    [Fact]
    public void ApplyServiceDeskTargets_WithNoServiceDeskFields_LeavesSettingsUntouched()
    {
        var properties = new Dictionary<string, string> { ["AutoCert__ServiceDesk__Provider"] = "Zammad" };

        AppSettingsService.ApplyServiceDeskTargets(new UpdateSettingsRequest(), properties);

        Assert.Equal("Zammad", properties["AutoCert__ServiceDesk__Provider"]);
        Assert.False(properties.ContainsKey(TargetsJsonKey));
    }

    [Fact]
    public void ApplyServiceDeskTargets_WithDefaultValuedFieldLeftBlank_AppliesTheCatalogDefault()
    {
        var properties = new Dictionary<string, string>();

        AppSettingsService.ApplyServiceDeskTargets(Upsert("a", "Zammad", "https://desk.example.com/", fields: new() { ["ApiToken"] = "token" }), properties);

        // Zammad's Group field defaults to "Users" in the catalog.
        Assert.Equal("Users", Assert.Single(Deserialize(properties)).Fields["Group"]);
    }

    private static List<ServiceDeskTarget> Deserialize(IDictionary<string, string> properties) =>
        JsonSerializer.Deserialize<List<ServiceDeskTarget>>(properties[TargetsJsonKey])!;

    private static UpdateSettingsRequest Upsert(
        string id,
        string providerKey,
        string? baseUrl = null,
        IReadOnlyList<string>? events = null,
        Dictionary<string, string>? fields = null) =>
        new()
        {
            ServiceDeskTargetUpsert = new ServiceDeskTargetUpsertRequest
            {
                Id = id,
                ProviderKey = providerKey,
                BaseUrl = baseUrl,
                Events = events ?? ["Completed", "Failed", "UpdateAvailable", "CredentialRotated", "CredentialRotationFailed", "AutomationFailed"],
                Fields = fields
            }
        };
}
