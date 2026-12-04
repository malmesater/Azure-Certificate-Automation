using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

using Azure.Core;
using Azure.Core.Pipeline;
using Azure.ResourceManager;
using Azure.Security.KeyVault.Secrets;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace AutoCert.Distribution.Tests;

public sealed class AzureApplicationGatewayDistributorTests
{
    private const string SubscriptionId = "11111111-1111-1111-1111-111111111111";
    private const string ResourceGroup = "rg-gateways";
    private const string GatewayName = "gw1";
    private const string SslCertificateName = "example-com";

    private static readonly AzureApplicationGatewayDistributor s_distributorWithNullArm = new(
        armClient: null!,
        secretClient: null!,
        options: Options.Create(new AzureDistributorOptions { SelfResourceId = $"/subscriptions/{SubscriptionId}/resourceGroups/rg/providers/Microsoft.Web/sites/bot" }),
        logger: NullLogger<AzureApplicationGatewayDistributor>.Instance);

    private static string GatewayResourceId => $"/subscriptions/{SubscriptionId}/resourceGroups/{ResourceGroup}/providers/Microsoft.Network/applicationGateways/{GatewayName}";

    #region CanHandle

    [Fact]
    public void CanHandle_MatchingTargetTypeWithAllRequirements_ReturnsTrue()
    {
        var target = CreateTarget();

        Assert.True(s_distributorWithNullArm.CanHandle(target));
    }

    [Fact]
    public void CanHandle_WrongTargetType_ReturnsFalse()
    {
        var target = CreateTarget(targetType: WellKnownTargetTypes.AzureAppService);

        Assert.False(s_distributorWithNullArm.CanHandle(target));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void CanHandle_BlankResourceGroup_ReturnsFalse(string resourceGroup)
    {
        var target = CreateTarget(resourceGroup: resourceGroup);

        Assert.False(s_distributorWithNullArm.CanHandle(target));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void CanHandle_BlankResourceName_ReturnsFalse(string resourceName)
    {
        var target = CreateTarget(resourceName: resourceName);

        Assert.False(s_distributorWithNullArm.CanHandle(target));
    }

    [Fact]
    public void CanHandle_MissingSslCertificateNameParameter_ReturnsFalse()
    {
        var target = CreateTarget(sslCertificateName: null);

        Assert.False(s_distributorWithNullArm.CanHandle(target));
    }

    [Fact]
    public void CanHandle_BlankSslCertificateNameParameter_ReturnsFalse()
    {
        var target = CreateTarget(sslCertificateName: "   ");

        Assert.False(s_distributorWithNullArm.CanHandle(target));
    }

    [Fact]
    public void CanHandle_PfxCertificateSource_ReturnsTrue()
    {
        var target = CreateTarget(certificateSource: "pfx");

        Assert.True(s_distributorWithNullArm.CanHandle(target));
    }

    [Fact]
    public void CanHandle_UnrecognizedCertificateSource_ReturnsFalse()
    {
        var target = CreateTarget(certificateSource: "bogus");

        Assert.False(s_distributorWithNullArm.CanHandle(target));
    }

    #endregion

    #region DistributeAsync

    [Fact]
    public async Task DistributeAsync_GatewayFetchFails_ReturnsFailure()
    {
        var handler = new FakeHandler();
        handler.OnGet(GatewayResourceId, _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent("{\"error\":{\"code\":\"ResourceNotFound\"}}", Encoding.UTF8, "application/json")
        });

        var distributor = CreateDistributor(handler);
        var target = CreateTarget();
        var context = CreateContext();

        var result = await distributor.DistributeAsync(context, target, TestContext.Current.CancellationToken);

        Assert.Equal(DistributionOutcome.Failed, result.Outcome);
        Assert.Contains("Failed to fetch Application Gateway", result.Error);
    }

    [Fact]
    public async Task DistributeAsync_NoUserAssignedIdentity_ReturnsFailure()
    {
        var handler = new FakeHandler();
        handler.OnGet(GatewayResourceId, _ => JsonResponse(BuildGatewayJson(withIdentity: false)));

        var distributor = CreateDistributor(handler);
        var target = CreateTarget();
        var context = CreateContext();

        var result = await distributor.DistributeAsync(context, target, TestContext.Current.CancellationToken);

        Assert.Equal(DistributionOutcome.Failed, result.Outcome);
        Assert.Contains("no user-assigned managed identity", result.Error);
    }

    [Fact]
    public async Task DistributeAsync_NoExistingCertificate_AddsNewEntryAndIssuesPut()
    {
        var handler = new FakeHandler();
        handler.OnGet(GatewayResourceId, _ => JsonResponse(BuildGatewayJson(withIdentity: true, includeSslCertificate: false)));

        string? putBody = null;
        handler.OnPut(GatewayResourceId, req =>
        {
            putBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return JsonResponse(BuildGatewayJson(withIdentity: true, includeSslCertificate: true));
        });

        var distributor = CreateDistributor(handler);
        var target = CreateTarget();
        var context = CreateContext();

        var result = await distributor.DistributeAsync(context, target, TestContext.Current.CancellationToken);

        Assert.Equal(DistributionOutcome.Succeeded, result.Outcome);
        Assert.NotNull(putBody);

        using var doc = JsonDocument.Parse(putBody!);
        var sslCerts = doc.RootElement.GetProperty("properties").GetProperty("sslCertificates");
        var cert = sslCerts.EnumerateArray().Single();
        Assert.Equal(SslCertificateName, cert.GetProperty("name").GetString());
        var secretId = cert.GetProperty("properties").GetProperty("keyVaultSecretId").GetString();
        Assert.Equal($"https://myvault.vault.azure.net/secrets/{context.CertificateName}", secretId);

        var linkStep = result.Steps.Single(s => s.Name == "link-keyvault-secret");
        Assert.Equal(DistributionOutcome.Succeeded, linkStep.Outcome);
        var refreshStep = result.Steps.Single(s => s.Name == "refresh-gateway");
        Assert.Equal(DistributionOutcome.Succeeded, refreshStep.Outcome);
    }

    [Fact]
    public async Task DistributeAsync_ExistingCertificateWithStaleSecretId_UpdatesSecretIdAndIssuesPut()
    {
        var handler = new FakeHandler();
        handler.OnGet(GatewayResourceId, _ => JsonResponse(BuildGatewayJson(withIdentity: true, includeSslCertificate: true, existingSecretId: "https://myvault.vault.azure.net/secrets/stale-cert")));

        string? putBody = null;
        handler.OnPut(GatewayResourceId, req =>
        {
            putBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return JsonResponse(BuildGatewayJson(withIdentity: true, includeSslCertificate: true));
        });

        var distributor = CreateDistributor(handler);
        var target = CreateTarget();
        var context = CreateContext();

        var result = await distributor.DistributeAsync(context, target, TestContext.Current.CancellationToken);

        Assert.Equal(DistributionOutcome.Succeeded, result.Outcome);
        Assert.NotNull(putBody);

        using var doc = JsonDocument.Parse(putBody!);
        var cert = doc.RootElement.GetProperty("properties").GetProperty("sslCertificates").EnumerateArray().Single();
        var secretId = cert.GetProperty("properties").GetProperty("keyVaultSecretId").GetString();
        Assert.Equal($"https://myvault.vault.azure.net/secrets/{context.CertificateName}", secretId);

        var linkStep = result.Steps.Single(s => s.Name == "link-keyvault-secret");
        Assert.Equal(DistributionOutcome.Succeeded, linkStep.Outcome);
    }

    [Fact]
    public async Task DistributeAsync_ExistingCertificateAlreadyUpToDate_StillIssuesPut()
    {
        var expectedSecretId = "https://myvault.vault.azure.net/secrets/example-com";

        var handler = new FakeHandler();
        handler.OnGet(GatewayResourceId, _ => JsonResponse(BuildGatewayJson(withIdentity: true, includeSslCertificate: true, existingSecretId: expectedSecretId)));

        var putCalled = false;
        handler.OnPut(GatewayResourceId, _ =>
        {
            putCalled = true;
            return JsonResponse(BuildGatewayJson(withIdentity: true, includeSslCertificate: true, existingSecretId: expectedSecretId));
        });

        var distributor = CreateDistributor(handler);
        var target = CreateTarget();
        var context = CreateContext();

        var result = await distributor.DistributeAsync(context, target, TestContext.Current.CancellationToken);

        Assert.True(putCalled);
        Assert.Equal(DistributionOutcome.Succeeded, result.Outcome);

        var linkStep = result.Steps.Single(s => s.Name == "link-keyvault-secret");
        Assert.Equal(DistributionOutcome.Skipped, linkStep.Outcome);
        var refreshStep = result.Steps.Single(s => s.Name == "refresh-gateway");
        Assert.Equal(DistributionOutcome.Succeeded, refreshStep.Outcome);
    }

    [Fact]
    public async Task DistributeAsync_NoMatchingListenerHostName_StillSucceeds()
    {
        var handler = new FakeHandler();
        // Listener bound to the certificate references a host name that isn't in the context's DnsNames.
        handler.OnGet(GatewayResourceId, _ => JsonResponse(BuildGatewayJson(withIdentity: true, includeSslCertificate: true, listenerHostName: "unrelated.example.com")));
        handler.OnPut(GatewayResourceId, _ => JsonResponse(BuildGatewayJson(withIdentity: true, includeSslCertificate: true, listenerHostName: "unrelated.example.com")));

        var distributor = CreateDistributor(handler);
        var target = CreateTarget();
        var context = CreateContext(); // DnsNames = ["example.com", "www.example.com"]

        var result = await distributor.DistributeAsync(context, target, TestContext.Current.CancellationToken);

        Assert.Equal(DistributionOutcome.Succeeded, result.Outcome);
    }

    [Fact]
    public async Task DistributeAsync_PfxNoUserAssignedIdentity_DoesNotFail()
    {
        var (pfxBase64, _) = CreateSelfSignedPfx();
        var context = CreateContext();

        var handler = new FakeHandler();
        handler.OnGet(GatewayResourceId, _ => JsonResponse(BuildGatewayJson(withIdentity: false, includeSslCertificate: false)));

        string? putBody = null;
        handler.OnPut(GatewayResourceId, req =>
        {
            putBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return JsonResponse(BuildGatewayJson(withIdentity: false, includeSslCertificate: true));
        });

        var secretClient = CreateSecretClient(CreateSecretHandler(context.CertificateName, context.CertificateVersion, pfxBase64));
        var distributor = CreateDistributor(handler, secretClient);
        var target = CreateTarget(certificateSource: "pfx");

        var result = await distributor.DistributeAsync(context, target, TestContext.Current.CancellationToken);

        Assert.Equal(DistributionOutcome.Succeeded, result.Outcome);
        Assert.NotNull(putBody);
    }

    [Fact]
    public async Task DistributeAsync_PfxNoExistingCertificate_EmbedsDataAndIssuesPut()
    {
        var (pfxBase64, leafRawData) = CreateSelfSignedPfx();
        var context = CreateContext();

        var handler = new FakeHandler();
        handler.OnGet(GatewayResourceId, _ => JsonResponse(BuildGatewayJson(withIdentity: true, includeSslCertificate: false)));

        string? putBody = null;
        handler.OnPut(GatewayResourceId, req =>
        {
            putBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return JsonResponse(BuildGatewayJson(withIdentity: true, includeSslCertificate: true, publicCertDataBase64: Convert.ToBase64String(leafRawData)));
        });

        var secretClient = CreateSecretClient(CreateSecretHandler(context.CertificateName, context.CertificateVersion, pfxBase64));
        var distributor = CreateDistributor(handler, secretClient);
        var target = CreateTarget(certificateSource: "pfx");

        var result = await distributor.DistributeAsync(context, target, TestContext.Current.CancellationToken);

        Assert.Equal(DistributionOutcome.Succeeded, result.Outcome);
        Assert.NotNull(putBody);

        using var doc = JsonDocument.Parse(putBody!);
        var cert = doc.RootElement.GetProperty("properties").GetProperty("sslCertificates").EnumerateArray().Single();
        var certProperties = cert.GetProperty("properties");
        Assert.True(certProperties.TryGetProperty("data", out var dataElement));
        Assert.False(string.IsNullOrEmpty(dataElement.GetString()));
        Assert.True(certProperties.TryGetProperty("password", out var passwordElement));
        Assert.False(string.IsNullOrEmpty(passwordElement.GetString()));
        Assert.False(certProperties.TryGetProperty("keyVaultSecretId", out _));

        var uploadStep = result.Steps.Single(s => s.Name == "upload-pfx");
        Assert.Equal(DistributionOutcome.Succeeded, uploadStep.Outcome);
    }

    [Fact]
    public async Task DistributeAsync_PfxAlreadyUpToDate_SkipsWithoutPut()
    {
        var (pfxBase64, leafRawData) = CreateSelfSignedPfx();
        var context = CreateContext();

        var handler = new FakeHandler();
        handler.OnGet(GatewayResourceId, _ => JsonResponse(BuildGatewayJson(withIdentity: true, includeSslCertificate: true, publicCertDataBase64: Convert.ToBase64String(leafRawData))));

        var putCalled = false;
        handler.OnPut(GatewayResourceId, _ =>
        {
            putCalled = true;
            return JsonResponse(BuildGatewayJson(withIdentity: true, includeSslCertificate: true, publicCertDataBase64: Convert.ToBase64String(leafRawData)));
        });

        var secretClient = CreateSecretClient(CreateSecretHandler(context.CertificateName, context.CertificateVersion, pfxBase64));
        var distributor = CreateDistributor(handler, secretClient);
        var target = CreateTarget(certificateSource: "pfx");

        var result = await distributor.DistributeAsync(context, target, TestContext.Current.CancellationToken);

        Assert.Equal(DistributionOutcome.Skipped, result.Outcome);
        Assert.False(putCalled);
    }

    [Fact]
    public async Task DistributeAsync_PfxSecretFetchFails_ReturnsFailure()
    {
        var context = CreateContext();

        var handler = new FakeHandler();
        handler.OnGet(GatewayResourceId, _ => JsonResponse(BuildGatewayJson(withIdentity: true, includeSslCertificate: false)));

        var secretHandler = new FakeHandler();
        secretHandler.OnGet($"/secrets/{context.CertificateName}/{context.CertificateVersion}", _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent("{\"error\":{\"code\":\"SecretNotFound\"}}", Encoding.UTF8, "application/json")
        });

        var secretClient = CreateSecretClient(secretHandler);
        var distributor = CreateDistributor(handler, secretClient);
        var target = CreateTarget(certificateSource: "pfx");

        var result = await distributor.DistributeAsync(context, target, TestContext.Current.CancellationToken);

        Assert.Equal(DistributionOutcome.Failed, result.Outcome);
        Assert.Contains("Failed to read the PFX certificate", result.Error);
    }

    #endregion

    private static AzureApplicationGatewayDistributor CreateDistributor(HttpMessageHandler handler, SecretClient? secretClient = null)
    {
        var transport = new HttpClientTransport(new HttpClient(handler));
        var armClientOptions = new ArmClientOptions { Transport = transport };
        var credential = new FakeTokenCredential();
        var armClient = new ArmClient(credential, SubscriptionId, armClientOptions);

        return new AzureApplicationGatewayDistributor(
            armClient,
            secretClient ?? CreateSecretClient(new FakeHandler()),
            Options.Create(new AzureDistributorOptions { SelfResourceId = $"/subscriptions/{SubscriptionId}/resourceGroups/rg/providers/Microsoft.Web/sites/bot" }),
            NullLogger<AzureApplicationGatewayDistributor>.Instance);
    }

    private static SecretClient CreateSecretClient(HttpMessageHandler handler)
    {
        var transport = new HttpClientTransport(new HttpClient(handler));
        var options = new SecretClientOptions { Transport = transport };
        return new SecretClient(new Uri("https://myvault.vault.azure.net/"), new FakeTokenCredential(), options);
    }

    /// <summary>Builds a throwaway self-signed certificate and returns its no-password PFX (base64, as Key Vault's secret "value" would be) alongside the leaf certificate's raw DER bytes (what Application Gateway's read-only "publicCertData" would echo back).</summary>
    private static (string PfxBase64, byte[] LeafRawData) CreateSelfSignedPfx()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=example.com", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(90));
        var pfxBytes = certificate.Export(X509ContentType.Pkcs12);
        return (Convert.ToBase64String(pfxBytes), certificate.RawData);
    }

    private static HttpMessageHandler CreateSecretHandler(string certificateName, string certificateVersion, string pfxBase64)
    {
        var handler = new FakeHandler();
        handler.OnGet($"/secrets/{certificateName}/{certificateVersion}", _ => JsonResponse($$"""
            {
              "value": "{{pfxBase64}}",
              "id": "https://myvault.vault.azure.net/secrets/{{certificateName}}/{{certificateVersion}}",
              "attributes": { "enabled": true }
            }
            """));
        return handler;
    }

    private static DistributionTarget CreateTarget(
        string? targetType = null,
        string resourceGroup = ResourceGroup,
        string resourceName = GatewayName,
        string? sslCertificateName = SslCertificateName,
        string? certificateSource = null) => new()
    {
        Id = "target-1",
        CertificateName = "example-com",
        TargetType = targetType ?? WellKnownTargetTypes.AzureApplicationGateway,
        SubscriptionId = SubscriptionId,
        ResourceGroup = resourceGroup,
        ResourceName = resourceName,
        Parameters = BuildParameters(sslCertificateName, certificateSource)
    };

    private static Dictionary<string, string> BuildParameters(string? sslCertificateName, string? certificateSource)
    {
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (sslCertificateName is not null)
        {
            parameters["sslCertificateName"] = sslCertificateName;
        }

        if (certificateSource is not null)
        {
            parameters["certificateSource"] = certificateSource;
        }

        return parameters;
    }

    private static DistributionContext CreateContext() => new()
    {
        CertificateName = "example-com",
        VaultName = "myvault",
        KeyVaultUri = new Uri("https://myvault.vault.azure.net/"),
        KeyVaultResourceId = "/subscriptions/11111111-1111-1111-1111-111111111111/resourceGroups/rg/providers/Microsoft.KeyVault/vaults/myvault",
        KeyVaultCertificateId = new Uri("https://myvault.vault.azure.net/certificates/example-com/abc123"),
        KeyVaultSecretId = new Uri("https://myvault.vault.azure.net/secrets/example-com/abc123"),
        CertificateVersion = "abc123",
        Thumbprint = "ABCDEF0123456789",
        NotBeforeUtc = DateTimeOffset.UtcNow,
        NotAfterUtc = DateTimeOffset.UtcNow.AddDays(90),
        DnsNames = ["example.com", "www.example.com"],
        CorrelationId = "correlation-1"
    };

    private static string BuildGatewayJson(
        bool withIdentity,
        bool includeSslCertificate = false,
        string? existingSecretId = null,
        string listenerHostName = "www.example.com",
        string? publicCertDataBase64 = null)
    {
        var identityJson = withIdentity
            ? "\"identity\":{\"type\":\"UserAssigned\",\"userAssignedIdentities\":{\"/subscriptions/11111111-1111-1111-1111-111111111111/resourceGroups/rg-gateways/providers/Microsoft.ManagedIdentity/userAssignedIdentities/gw-identity\":{}}},"
            : string.Empty;

        var certPropertiesJson = "\"keyVaultSecretId\":\"" + (existingSecretId ?? "https://myvault.vault.azure.net/secrets/example-com") + "\""
            + (publicCertDataBase64 is null ? string.Empty : ",\"publicCertData\":\"" + publicCertDataBase64 + "\"");

        var sslCertificatesJson = includeSslCertificate
            ? "\"sslCertificates\":[{\"id\":\"" + GatewayResourceId + "/sslCertificates/" + SslCertificateName + "\",\"name\":\"" + SslCertificateName + "\",\"properties\":{" + certPropertiesJson + "}}],"
            : "\"sslCertificates\":[],";

        var httpListenersJson = includeSslCertificate
            ? "\"httpListeners\":[{\"id\":\"" + GatewayResourceId + "/httpListeners/listener1\",\"name\":\"listener1\",\"properties\":{\"hostName\":\"" + listenerHostName + "\",\"sslCertificate\":{\"id\":\"" + GatewayResourceId + "/sslCertificates/" + SslCertificateName + "\"}}}],"
            : "\"httpListeners\":[],";

        return $$"""
            {
              "id": "{{GatewayResourceId}}",
              "name": "{{GatewayName}}",
              "location": "eastus",
              "tags": {},
              {{identityJson}}
              "properties": {
                {{sslCertificatesJson}}
                {{httpListenersJson}}
                "gatewayIPConfigurations": [],
                "frontendIPConfigurations": [],
                "frontendPorts": [],
                "backendAddressPools": [],
                "backendHttpSettingsCollection": []
              }
            }
            """;
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Dictionary<(HttpMethod Method, string Path), Func<HttpRequestMessage, HttpResponseMessage>> _routes = new();

        public void OnGet(string resourceId, Func<HttpRequestMessage, HttpResponseMessage> responder)
            => _routes[(HttpMethod.Get, resourceId)] = responder;

        public void OnPut(string resourceId, Func<HttpRequestMessage, HttpResponseMessage> responder)
            => _routes[(HttpMethod.Put, resourceId)] = responder;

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
                Content = new StringContent($"{{\"error\":{{\"code\":\"NotFound\",\"message\":\"No route for {request.Method} {path}\"}}}}", Encoding.UTF8, "application/json")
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
