using AutoCert.App.Notifications;
using AutoCert.App.Options;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class WebhookPayloadBuilderFactoryTests
{
    [Theory]
    [InlineData("https://hooks.slack.com/services/example", typeof(SlackPayloadBuilder))]
    [InlineData("https://prod-00.japaneast.logic.azure.com/workflows/example", typeof(TeamsPayloadBuilder))]
    [InlineData("https://example.environment.api.powerplatform.com/powerautomate/automations/direct/workflows/example", typeof(TeamsPayloadBuilder))]
    [InlineData("https://webhook.example/", typeof(GenericPayloadBuilder))]
    public void Create_WithAutomaticPayloadType_DetectsEndpoint(string endpoint, Type expectedType)
    {
        var builder = WebhookPayloadBuilderFactory.Create(CreateAutoCertOptions(), WebhookPayloadType.Auto, new Uri(endpoint));

        Assert.IsType(expectedType, builder);
    }

    [Fact]
    public void Create_WithExplicitGenericPayloadType_OverridesLogicAppsEndpoint()
    {
        var builder = WebhookPayloadBuilderFactory.Create(
            CreateAutoCertOptions(),
            WebhookPayloadType.Generic,
            new Uri("https://prod-00.japaneast.logic.azure.com/workflows/example"));

        Assert.IsType<GenericPayloadBuilder>(builder);
    }

    [Fact]
    public void Create_WithExplicitTeamsPayloadType_OverridesEndpointDetection()
    {
        var builder = WebhookPayloadBuilderFactory.Create(CreateAutoCertOptions(), WebhookPayloadType.Teams, new Uri("https://webhook.example/"));

        Assert.IsType<TeamsPayloadBuilder>(builder);
    }

    private static AutoCertOptions CreateAutoCertOptions()
    {
        return new AutoCertOptions
        {
            Contacts = "admin@example.com",
            Endpoint = new Uri("https://acme.example/directory"),
            VaultBaseUrl = "https://vault.example/",
            SelfResourceId = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-example/providers/Microsoft.Web/sites/func-example"
        };
    }
}
