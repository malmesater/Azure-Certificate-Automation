using System.Net;
using System.Text;

using AutoCert.App.Models;
using AutoCert.App.Notifications;
using AutoCert.App.Options;

using Xunit;

namespace AutoCert.App.Tests;

/// <summary>
/// Phase 44 Part C: one authenticator for every provider, driven by the auth mode its catalog
/// entry declares. The four modes with no shipped provider yet are covered here so Part E's
/// clients inherit working authentication rather than re-deriving it.
/// </summary>
public sealed class ServiceDeskAuthenticatorTests
{
    [Fact]
    public async Task Basic_SendsUsernameAndPassword()
    {
        var request = await Authenticate(ServiceDeskAuthMode.Basic, fields: new() { ["Username"] = "svc" }, secrets: new() { ["Password"] = "hunter2" });

        Assert.Equal("Basic", request.Headers.Authorization?.Scheme);
        Assert.Equal("svc:hunter2", Decode(request));
    }

    [Fact]
    public async Task Basic_WithAnApiTokenInsteadOfAPassword_UsesTheTokenAsThePassword()
    {
        // Jira Cloud's "e-mail : API token" is plain Basic auth with a differently-named secret.
        var request = await Authenticate(ServiceDeskAuthMode.Basic, fields: new() { ["Username"] = "user@example.com" }, secrets: new() { ["ApiToken"] = "jira-token" });

        Assert.Equal("user@example.com:jira-token", Decode(request));
    }

    [Fact]
    public async Task StaticToken_SendsZammadsTokenHeader()
    {
        var request = await Authenticate(ServiceDeskAuthMode.StaticToken, secrets: new() { ["ApiToken"] = "zammad-token" });

        Assert.Equal("Token", request.Headers.Authorization?.Scheme);
        Assert.Equal("token=zammad-token", request.Headers.Authorization?.Parameter);
    }

    [Fact]
    public async Task StaticToken_WithNoToken_FallsBackToBasic()
    {
        var request = await Authenticate(ServiceDeskAuthMode.StaticToken, fields: new() { ["Username"] = "svc" }, secrets: new() { ["Password"] = "hunter2" });

        Assert.Equal("Basic", request.Headers.Authorization?.Scheme);
        Assert.Equal("svc:hunter2", Decode(request));
    }

    [Fact]
    public async Task ApiKeyAsBasicUser_PutsTheKeyInTheUsernamePosition()
    {
        var request = await Authenticate(ServiceDeskAuthMode.ApiKeyAsBasicUser, secrets: new() { ["ApiKey"] = "fresh-key" });

        Assert.Equal("fresh-key:X", Decode(request));
    }

    [Fact]
    public async Task EmailTokenAsBasic_AppendsZendesksTokenSuffix()
    {
        var request = await Authenticate(
            ServiceDeskAuthMode.EmailTokenAsBasic,
            fields: new() { ["Username"] = "agent@example.com" },
            secrets: new() { ["ApiToken"] = "zendesk-token" });

        Assert.Equal("agent@example.com/token:zendesk-token", Decode(request));
    }

    [Fact]
    public async Task Bearer_SendsTheTokenAsABearerHeader()
    {
        var request = await Authenticate(ServiceDeskAuthMode.Bearer, secrets: new() { ["ApiToken"] = "pat-value" });

        Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
        Assert.Equal("pat-value", request.Headers.Authorization?.Parameter);
    }

    [Fact]
    public async Task OAuth2_FetchesAnAccessTokenAndSendsItAsABearerHeader()
    {
        var handler = new TokenEndpointHandler("issued-token", expiresInSeconds: 3600);
        var request = await Authenticate(ServiceDeskAuthMode.OAuth2ClientCredentials, OAuthFields(), OAuthSecrets(), handler);

        Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
        Assert.Equal("issued-token", request.Headers.Authorization?.Parameter);
        Assert.Equal("https://desk.example.com/oauth/token", handler.RequestUri?.ToString());
        Assert.Contains("grant_type=client_credentials", handler.LastForm, StringComparison.Ordinal);
        Assert.Contains("scope=tickets", handler.LastForm, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OAuth2_ReusesACachedTokenInsteadOfFetchingOnePerRequest()
    {
        var handler = new TokenEndpointHandler("issued-token", expiresInSeconds: 3600);
        var authenticator = new ServiceDeskAuthenticator(new StubHttpClientFactory(new HttpClient(handler)));
        var descriptor = Descriptor(ServiceDeskAuthMode.OAuth2ClientCredentials);
        var target = Target(OAuthFields(), OAuthSecrets());

        for (var i = 0; i < 3; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://desk.example.com/tickets");

            await authenticator.ApplyAsync(request, descriptor, target, TestContext.Current.CancellationToken);
        }

        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task OAuth2_WithAnAlreadyExpiredToken_FetchesAFreshOneEachTime()
    {
        // expires_in inside the refresh skew means the token is never servable from cache.
        var handler = new TokenEndpointHandler("issued-token", expiresInSeconds: 1);
        var authenticator = new ServiceDeskAuthenticator(new StubHttpClientFactory(new HttpClient(handler)));
        var descriptor = Descriptor(ServiceDeskAuthMode.OAuth2ClientCredentials);
        var target = Target(OAuthFields(), OAuthSecrets());

        for (var i = 0; i < 2; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://desk.example.com/tickets");

            await authenticator.ApplyAsync(request, descriptor, target, TestContext.Current.CancellationToken);
        }

        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task OAuth2_WithNoClientCredentials_Throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await Authenticate(ServiceDeskAuthMode.OAuth2ClientCredentials, OAuthFields(), secrets: []));
    }

    [Fact]
    public async Task OAuth2_WhenTheTokenEndpointFails_Throws()
    {
        var handler = new TokenEndpointHandler(null, 0, HttpStatusCode.Unauthorized);

        await Assert.ThrowsAsync<HttpRequestException>(async () =>
            await Authenticate(ServiceDeskAuthMode.OAuth2ClientCredentials, OAuthFields(), OAuthSecrets(), handler));
    }

    [Fact]
    public async Task Basic_WithNoUsername_LeavesTheRequestUnauthenticated()
    {
        var request = await Authenticate(ServiceDeskAuthMode.Basic, secrets: new() { ["Password"] = "hunter2" });

        Assert.Null(request.Headers.Authorization);
    }

    private static Dictionary<string, string> OAuthFields() => new() { ["TokenUrl"] = "oauth/token", ["Scope"] = "tickets" };

    private static Dictionary<string, string> OAuthSecrets() => new() { ["ClientId"] = "client", ["ClientSecret"] = "secret" };

    private static async Task<HttpRequestMessage> Authenticate(
        ServiceDeskAuthMode authMode,
        Dictionary<string, string>? fields = null,
        Dictionary<string, string>? secrets = null,
        HttpMessageHandler? handler = null)
    {
        var authenticator = new ServiceDeskAuthenticator(new StubHttpClientFactory(new HttpClient(handler ?? new TokenEndpointHandler("unused", 3600))));
        var request = new HttpRequestMessage(HttpMethod.Post, "https://desk.example.com/tickets");

        await authenticator.ApplyAsync(request, Descriptor(authMode), Target(fields, secrets));

        return request;
    }

    private static string? Decode(HttpRequestMessage request) =>
        request.Headers.Authorization?.Parameter is { } parameter ? Encoding.UTF8.GetString(Convert.FromBase64String(parameter)) : null;

    private static ServiceDeskProviderDescriptor Descriptor(ServiceDeskAuthMode authMode) => new()
    {
        Key = "Test",
        DisplayName = "Test provider",
        AuthMode = authMode,
        Fields = []
    };

    private static ServiceDeskTarget Target(Dictionary<string, string>? fields, Dictionary<string, string>? secrets) => new()
    {
        Id = "a",
        ProviderKey = "Test",
        BaseUrl = new Uri("https://desk.example.com/"),
        Fields = fields ?? [],
        Secrets = secrets ?? []
    };

    private sealed class StubHttpClientFactory(HttpClient httpClient) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => httpClient;
    }

    private sealed class TokenEndpointHandler(string? accessToken, int expiresInSeconds, HttpStatusCode statusCode = HttpStatusCode.OK) : HttpMessageHandler
    {
        private int _requestCount;

        public int RequestCount => _requestCount;

        public Uri? RequestUri { get; private set; }

        public string LastForm { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requestCount);

            RequestUri = request.RequestUri;
            LastForm = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);

            if (statusCode != HttpStatusCode.OK)
            {
                return new HttpResponseMessage(statusCode) { Content = new StringContent("denied") };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"access_token":"{{accessToken}}","expires_in":{{expiresInSeconds}},"token_type":"Bearer"}""", Encoding.UTF8, "application/json")
            };
        }
    }
}
