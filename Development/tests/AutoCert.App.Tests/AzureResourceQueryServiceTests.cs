using System.Net;
using System.Text;

using AutoCert.App.Services;
using AutoCert.Distribution;

using Azure.Core;
using Azure.Core.Pipeline;
using Azure.ResourceManager;

using Microsoft.Extensions.Logging.Abstractions;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class AzureResourceQueryServiceTests
{
    private const string SubscriptionA = "11111111-1111-1111-1111-111111111111";
    private const string SubscriptionB = "22222222-2222-2222-2222-222222222222";
    private const string SelfResourceId = $"/subscriptions/{SubscriptionA}/resourceGroups/rg-bot/providers/Microsoft.Web/sites/bot";

    [Theory]
    [InlineData("app-service", null, "Microsoft.Web/sites")]
    [InlineData("front-door", null, "Microsoft.Cdn/profiles")]
    [InlineData("app-gateway", null, "Microsoft.Network/applicationGateways")]
    [InlineData("api-management", null, "Microsoft.ApiManagement/service")]
    [InlineData("container-apps", null, "Microsoft.App/containerApps")]
    [InlineData("aks", null, "Microsoft.ContainerService/managedClusters")]
    [InlineData("virtual-machine", "azure", "Microsoft.Compute/virtualMachines")]
    [InlineData("virtual-machine", null, "Microsoft.Compute/virtualMachines")]
    [InlineData("virtual-machine", "arc", "Microsoft.HybridCompute/machines")]
    [InlineData("unknown", null, null)]
    [InlineData(null, null, null)]
    public void ResolveResourceType_MapsEveryCategory(string? category, string? platform, string? expected)
    {
        Assert.Equal(expected, AzureResourceQueryService.ResolveResourceType(category, platform));
    }

    [Fact]
    public async Task ListAsync_CombinesSubscriptions_SortsByName_AndExcludesSelf()
    {
        var handler = new FakeHandler();
        handler.On("/subscriptions", _ => Json($$"""
            {"value":[
              {"id":"/subscriptions/{{SubscriptionA}}","subscriptionId":"{{SubscriptionA}}","displayName":"Sub A","state":"Enabled"},
              {"id":"/subscriptions/{{SubscriptionB}}","subscriptionId":"{{SubscriptionB}}","displayName":"Sub B","state":"Enabled"}
            ]}
            """));
        handler.On($"/subscriptions/{SubscriptionA}/resources", request =>
        {
            Assert.Contains("resourceType eq 'Microsoft.Web/sites'", Uri.UnescapeDataString(request.RequestUri!.Query));
            return Json($$"""
                {"value":[
                  {"id":"/subscriptions/{{SubscriptionA}}/resourceGroups/rg-web/providers/Microsoft.Web/sites/zeta","name":"zeta","type":"Microsoft.Web/sites","location":"swedencentral"},
                  {"id":"{{SelfResourceId}}","name":"bot","type":"Microsoft.Web/sites","location":"swedencentral"}
                ]}
                """);
        });
        handler.On($"/subscriptions/{SubscriptionB}/resources", _ => Json($$"""
            {"value":[
              {"id":"/subscriptions/{{SubscriptionB}}/resourceGroups/rg-other/providers/Microsoft.Web/sites/alpha","name":"alpha","type":"Microsoft.Web/sites","location":"westeurope"}
            ]}
            """));

        var result = await CreateService(handler).ListAsync("Microsoft.Web/sites", TestContext.Current.CancellationToken);

        Assert.Collection(
            result,
            item =>
            {
                Assert.Equal("alpha", item.Name);
                Assert.Equal("rg-other", item.ResourceGroup);
                Assert.Equal(SubscriptionB, item.SubscriptionId);
                Assert.Equal("Sub B", item.SubscriptionName);
            },
            item =>
            {
                Assert.Equal("zeta", item.Name);
                Assert.Equal("rg-web", item.ResourceGroup);
                Assert.Equal(SubscriptionA, item.SubscriptionId);
            });
    }

    [Fact]
    public async Task ListAsync_SkipsSubscriptionThatFails()
    {
        var handler = new FakeHandler();
        handler.On("/subscriptions", _ => Json($$"""
            {"value":[
              {"id":"/subscriptions/{{SubscriptionA}}","subscriptionId":"{{SubscriptionA}}","displayName":"Sub A","state":"Enabled"},
              {"id":"/subscriptions/{{SubscriptionB}}","subscriptionId":"{{SubscriptionB}}","displayName":"Sub B","state":"Enabled"}
            ]}
            """));
        handler.On($"/subscriptions/{SubscriptionA}/resources", _ => new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StringContent("""{"error":{"code":"AuthorizationFailed","message":"no"}}""", Encoding.UTF8, "application/json")
        });
        handler.On($"/subscriptions/{SubscriptionB}/resources", _ => Json($$"""
            {"value":[
              {"id":"/subscriptions/{{SubscriptionB}}/resourceGroups/rg/providers/Microsoft.Network/applicationGateways/gw","name":"gw","type":"Microsoft.Network/applicationGateways","location":"swedencentral"}
            ]}
            """));

        var result = await CreateService(handler).ListAsync("Microsoft.Network/applicationGateways", TestContext.Current.CancellationToken);

        var item = Assert.Single(result);
        Assert.Equal("gw", item.Name);
    }

    private static AzureResourceQueryService CreateService(HttpMessageHandler handler)
    {
        var armClient = new ArmClient(
            new FakeTokenCredential(),
            defaultSubscriptionId: null,
            new ArmClientOptions { Transport = new HttpClientTransport(new HttpClient(handler)) });

        return new AzureResourceQueryService(
            armClient,
            Microsoft.Extensions.Options.Options.Create(new AzureDistributorOptions { SelfResourceId = SelfResourceId }),
            NullLogger<AzureResourceQueryService>.Instance);
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>> _routes = new(StringComparer.OrdinalIgnoreCase);

        public void On(string path, Func<HttpRequestMessage, HttpResponseMessage> responder) => _routes[path] = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath.TrimEnd('/');

            return Task.FromResult(_routes.TryGetValue(path, out var responder)
                ? responder(request)
                : new HttpResponseMessage(HttpStatusCode.NotFound)
                {
                    Content = new StringContent($$$"""{"error":{"code":"NotFound","message":"No route for {{{path}}}"}}""", Encoding.UTF8, "application/json")
                });
        }
    }

    private sealed class FakeTokenCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
            => new("fake-token", DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
            => new(GetToken(requestContext, cancellationToken));
    }
}
