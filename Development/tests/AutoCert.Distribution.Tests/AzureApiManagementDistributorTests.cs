using System.Net;
using System.Text;

using Azure.Core;
using Azure.Core.Pipeline;
using Azure.ResourceManager;
using Azure.ResourceManager.ApiManagement;
using Azure.ResourceManager.ApiManagement.Models;
using Azure.Security.KeyVault.Secrets;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace AutoCert.Distribution.Tests;

public sealed class AzureApiManagementDistributorTests
{
    private const string SubscriptionId = "11111111-1111-1111-1111-111111111111";
    private const string ResourceGroup = "rg-apis";
    private const string ServiceName = "apim1";
    private const string HostName = "api.example.com";
    private const string ServiceResourceId = $"/subscriptions/{SubscriptionId}/resourceGroups/{ResourceGroup}/providers/Microsoft.ApiManagement/service/{ServiceName}";

    [Fact]
    public async Task DistributeAsync_NewHostname_CreatesCnameToGatewayBeforePatching()
    {
        var handler = new FakeHandler();
        handler.On(HttpMethod.Get, ServiceResourceId, _ => Json(BuildServiceJson(existingHostName: null)));
        var patched = false;
        handler.On(HttpMethod.Patch, ServiceResourceId, _ =>
        {
            patched = true;
            return Json(BuildServiceJson(existingHostName: HostName));
        });
        var provisioner = new RecordingDnsProvisioner(() => Assert.False(patched, "The CNAME must exist before API Management validates the hostname."));

        var result = await CreateDistributor(handler, provisioner).DistributeAsync(CreateContext(), CreateTarget(), TestContext.Current.CancellationToken);

        // The PATCH is started, not awaited (it can take ~80 minutes), so a fake 200 still reads as InProgress.
        Assert.Contains(result.Outcome, new[] { DistributionOutcome.Succeeded, DistributionOutcome.InProgress });
        Assert.True(patched);
        var (hostName, records) = Assert.Single(provisioner.Calls);
        Assert.Equal(HostName, hostName);
        var record = Assert.Single(records);
        Assert.Equal(DnsRecordKind.Cname, record.Kind);
        Assert.Equal("", record.NamePrefix);
        Assert.Equal($"{ServiceName}.azure-api.net", record.Value);
        Assert.Contains(result.Steps, step => step.Name == $"auto-bind-{HostName}" && step.Outcome == DistributionOutcome.Succeeded);
    }

    [Fact]
    public async Task DistributeAsync_HostnameAlreadyConfigured_DoesNotTouchDns()
    {
        var handler = new FakeHandler();
        handler.On(HttpMethod.Get, ServiceResourceId, _ => Json(BuildServiceJson(existingHostName: HostName)));
        var provisioner = new RecordingDnsProvisioner();

        var result = await CreateDistributor(handler, provisioner).DistributeAsync(CreateContext(), CreateTarget(), TestContext.Current.CancellationToken);

        Assert.Equal(DistributionOutcome.Skipped, result.Outcome);
        Assert.Empty(provisioner.Calls);
    }

    [Fact]
    public async Task DistributeAsync_ZoneNotManaged_StillPatchesWithoutAutoBindStep()
    {
        var handler = new FakeHandler();
        handler.On(HttpMethod.Get, ServiceResourceId, _ => Json(BuildServiceJson(existingHostName: null)));
        handler.On(HttpMethod.Patch, ServiceResourceId, _ => Json(BuildServiceJson(existingHostName: HostName)));
        var provisioner = new RecordingDnsProvisioner(failWith: new InvalidOperationException("No DNS zone matches api.example.com."));

        var result = await CreateDistributor(handler, provisioner).DistributeAsync(CreateContext(), CreateTarget(), TestContext.Current.CancellationToken);

        Assert.Contains(result.Outcome, new[] { DistributionOutcome.Succeeded, DistributionOutcome.InProgress });
        Assert.Single(provisioner.Calls);
        Assert.DoesNotContain(result.Steps, step => step.Name.StartsWith("auto-bind-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DistributeAsync_WildcardHostname_SkipsDns()
    {
        var handler = new FakeHandler();
        handler.On(HttpMethod.Get, ServiceResourceId, _ => Json(BuildServiceJson(existingHostName: null)));
        handler.On(HttpMethod.Patch, ServiceResourceId, _ => Json(BuildServiceJson(existingHostName: "*.example.com")));
        var provisioner = new RecordingDnsProvisioner();

        await CreateDistributor(handler, provisioner).DistributeAsync(CreateContext(), CreateTarget(hostName: "*.example.com"), TestContext.Current.CancellationToken);

        Assert.Empty(provisioner.Calls);
    }

    [Fact]
    public void ResolveDefaultHostName_MapsEachEndpointToItsOwnHost()
    {
        var data = ArmApiManagementModelFactory.ApiManagementServiceData(
            gatewayUri: new Uri("https://apim1.azure-api.net"),
            portalUri: new Uri("https://apim1.portal.azure-api.net"),
            managementApiUri: new Uri("https://apim1.management.azure-api.net"),
            scmUri: new Uri("https://apim1.scm.azure-api.net"),
            developerPortalUri: new Uri("https://apim1.developer.azure-api.net"));

        Assert.Equal("apim1.azure-api.net", AzureApiManagementDistributor.ResolveDefaultHostName(data, HostnameType.Proxy));
        Assert.Equal("apim1.portal.azure-api.net", AzureApiManagementDistributor.ResolveDefaultHostName(data, HostnameType.Portal));
        Assert.Equal("apim1.management.azure-api.net", AzureApiManagementDistributor.ResolveDefaultHostName(data, HostnameType.Management));
        Assert.Equal("apim1.scm.azure-api.net", AzureApiManagementDistributor.ResolveDefaultHostName(data, HostnameType.Scm));
        Assert.Equal("apim1.developer.azure-api.net", AzureApiManagementDistributor.ResolveDefaultHostName(data, HostnameType.DeveloperPortal));
        Assert.Null(AzureApiManagementDistributor.ResolveDefaultHostName(data, HostnameType.ConfigurationApi));
    }

    private static AzureApiManagementDistributor CreateDistributor(HttpMessageHandler handler, IHostNameDnsProvisioner provisioner)
    {
        var armClient = new ArmClient(new FakeTokenCredential(), SubscriptionId, new ArmClientOptions { Transport = new HttpClientTransport(new HttpClient(handler)) });
        var secretClient = new SecretClient(new Uri("https://myvault.vault.azure.net/"), new FakeTokenCredential(), new SecretClientOptions { Transport = new HttpClientTransport(new HttpClient(new FakeHandler())) });

        return new AzureApiManagementDistributor(
            armClient,
            secretClient,
            provisioner,
            Options.Create(new AzureDistributorOptions { SelfResourceId = $"/subscriptions/{SubscriptionId}/resourceGroups/rg/providers/Microsoft.Web/sites/bot" }),
            NullLogger<AzureApiManagementDistributor>.Instance);
    }

    private static DistributionTarget CreateTarget(string hostName = HostName) => new()
    {
        Id = "target-1",
        CertificateName = "example-com",
        TargetType = WellKnownTargetTypes.AzureApiManagement,
        SubscriptionId = SubscriptionId,
        ResourceGroup = ResourceGroup,
        ResourceName = ServiceName,
        Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["hostName"] = hostName }
    };

    private static DistributionContext CreateContext() => new()
    {
        CertificateName = "example-com",
        VaultName = "myvault",
        KeyVaultUri = new Uri("https://myvault.vault.azure.net/"),
        KeyVaultResourceId = $"/subscriptions/{SubscriptionId}/resourceGroups/rg/providers/Microsoft.KeyVault/vaults/myvault",
        KeyVaultCertificateId = new Uri("https://myvault.vault.azure.net/certificates/example-com/abc123"),
        KeyVaultSecretId = new Uri("https://myvault.vault.azure.net/secrets/example-com/abc123"),
        CertificateVersion = "abc123",
        Thumbprint = "ABCDEF0123456789",
        NotBeforeUtc = DateTimeOffset.UtcNow,
        NotAfterUtc = DateTimeOffset.UtcNow.AddDays(90),
        DnsNames = [HostName],
        CorrelationId = "correlation-1"
    };

    /// <summary>A service with a system-assigned identity; optionally already carrying a Key Vault-linked Proxy hostname for <paramref name="existingHostName"/>.</summary>
    private static string BuildServiceJson(string? existingHostName)
    {
        var hostnameConfigurations = existingHostName is null
            ? ""
            : $$"""
              {
                "type": "Proxy",
                "hostName": "{{existingHostName}}",
                "keyVaultId": "https://myvault.vault.azure.net/secrets/example-com",
                "certificateSource": "KeyVault",
                "defaultSslBinding": false,
                "negotiateClientCertificate": false
              }
              """;

        return $$"""
            {
              "id": "{{ServiceResourceId}}",
              "name": "{{ServiceName}}",
              "type": "Microsoft.ApiManagement/service",
              "location": "swedencentral",
              "sku": { "name": "Developer", "capacity": 1 },
              "identity": { "type": "SystemAssigned", "principalId": "22222222-2222-2222-2222-222222222222", "tenantId": "33333333-3333-3333-3333-333333333333" },
              "properties": {
                "publisherEmail": "admin@example.com",
                "publisherName": "Example",
                "provisioningState": "Succeeded",
                "gatewayUrl": "https://{{ServiceName}}.azure-api.net",
                "portalUrl": "https://{{ServiceName}}.portal.azure-api.net",
                "managementApiUrl": "https://{{ServiceName}}.management.azure-api.net",
                "scmUrl": "https://{{ServiceName}}.scm.azure-api.net",
                "developerPortalUrl": "https://{{ServiceName}}.developer.azure-api.net",
                "hostnameConfigurations": [{{hostnameConfigurations}}]
              }
            }
            """;
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class RecordingDnsProvisioner(Action? onProvision = null, Exception? failWith = null) : IHostNameDnsProvisioner
    {
        public List<(string HostName, IReadOnlyList<DnsRecordSpec> Records)> Calls { get; } = [];

        public Task<TimeSpan> ProvisionAsync(string hostName, IReadOnlyList<DnsRecordSpec> records, CancellationToken cancellationToken = default)
        {
            Calls.Add((hostName, records));
            onProvision?.Invoke();
            return failWith is null ? Task.FromResult(TimeSpan.Zero) : Task.FromException<TimeSpan>(failWith);
        }

        public Task<bool> RequiresManualBindingAsync(string hostName, CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Dictionary<(HttpMethod Method, string Path), Func<HttpRequestMessage, HttpResponseMessage>> _routes = new();

        public void On(HttpMethod method, string path, Func<HttpRequestMessage, HttpResponseMessage> responder) => _routes[(method, path)] = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;

            foreach (var ((method, routePath), responder) in _routes)
            {
                if (method == request.Method && path.Equals(routePath, StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult(responder(request));
                }
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent($$$"""{"error":{"code":"NotFound","message":"No route for {{{request.Method}}} {{{path}}}"}}""", Encoding.UTF8, "application/json")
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
