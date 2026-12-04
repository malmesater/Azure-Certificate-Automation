using System.Net;
using System.Text.Json;

using AutoCert.App.Notifications;
using AutoCert.App.Options;

using Xunit;

namespace AutoCert.App.Tests;

/// <summary>
/// Phase 44 Part D: the shared client base plus the two shipped clients. Asserts the request each
/// provider actually puts on the wire — the URL, the credentials, and the ticket body mapping.
/// </summary>
public sealed class ServiceDeskClientTests
{
    [Fact]
    public async Task ZammadClient_PostsToTheTicketsApiWithTokenAuthAndTheMappedBody()
    {
        var handler = new CapturingHttpMessageHandler();
        var target = Target("Zammad", fields: new() { ["Group"] = "Certificates", ["RequesterEmail"] = "automation@example.com" }, secrets: new() { ["ApiToken"] = "zammad-token" });

        await Resolve(handler, target).CreateTicketAsync(new ServiceDeskTicket("Subject", "Description", ServiceDeskUrgency.High), TestContext.Current.CancellationToken);

        Assert.Equal("https://desk.example.com/api/v1/tickets", handler.RequestUri?.ToString());
        Assert.Equal("Token", handler.AuthorizationScheme);
        Assert.Equal("token=zammad-token", handler.AuthorizationParameter);

        var body = handler.BodyElement;

        Assert.Equal("Subject", body.GetProperty("title").GetString());
        Assert.Equal("Certificates", body.GetProperty("group").GetString());
        Assert.Equal("guess:automation@example.com", body.GetProperty("customer_id").GetString());
        Assert.Equal(3, body.GetProperty("priority_id").GetInt32());
        Assert.Equal("Description", body.GetProperty("article").GetProperty("body").GetString());
    }

    [Fact]
    public async Task ZammadClient_WithoutAnApiToken_FallsBackToBasicAuth()
    {
        var handler = new CapturingHttpMessageHandler();
        var target = Target("Zammad", fields: new() { ["Username"] = "svc" }, secrets: new() { ["Password"] = "hunter2" });

        await Resolve(handler, target).CreateTicketAsync(new ServiceDeskTicket("Subject", "Description", ServiceDeskUrgency.Normal), TestContext.Current.CancellationToken);

        Assert.Equal("Basic", handler.AuthorizationScheme);
        Assert.Equal("svc:hunter2", handler.DecodedBasicCredentials);

        // The reporter falls back to the authenticating user (looked up by id) when no requester
        // e-mail is set, and the group falls back to Zammad's own default.
        Assert.Equal("42", handler.BodyElement.GetProperty("customer_id").GetString());
        Assert.Equal("Users", handler.BodyElement.GetProperty("group").GetString());
        Assert.Equal(2, handler.BodyElement.GetProperty("priority_id").GetInt32());
    }

    [Fact]
    public async Task ZammadClient_WithOnlyAnApiToken_FilesTheTicketOnTheTokenOwner()
    {
        var handler = new CapturingHttpMessageHandler();
        var target = Target("Zammad", secrets: new() { ["ApiToken"] = "zammad-token" });

        await Resolve(handler, target).CreateTicketAsync(new ServiceDeskTicket("Subject", "Description", ServiceDeskUrgency.Normal), TestContext.Current.CancellationToken);

        // Zammad rejects a ticket without a customer, and a token has no username to fall back on,
        // so the token owner's id is looked up first — with the same token.
        Assert.Equal(
            ["GET https://desk.example.com/api/v1/users/me", "POST https://desk.example.com/api/v1/tickets"],
            handler.Requests);
        Assert.Equal("Token", handler.AuthorizationScheme);
        Assert.Equal("42", handler.BodyElement.GetProperty("customer_id").GetString());
    }

    [Fact]
    public async Task ServiceNowClient_PostsToTheTableApiWithBasicAuthAndTheMappedBody()
    {
        var handler = new CapturingHttpMessageHandler();
        var target = Target("ServiceNow", fields: new() { ["Username"] = "integration" }, secrets: new() { ["Password"] = "hunter2" });

        await Resolve(handler, target).CreateTicketAsync(new ServiceDeskTicket("Subject", "Description", ServiceDeskUrgency.Low), TestContext.Current.CancellationToken);

        Assert.Equal("https://desk.example.com/api/now/table/incident", handler.RequestUri?.ToString());
        Assert.Equal("integration:hunter2", handler.DecodedBasicCredentials);

        var body = handler.BodyElement;

        Assert.Equal("Subject", body.GetProperty("short_description").GetString());
        Assert.Equal("Description", body.GetProperty("description").GetString());
        Assert.Equal("3", body.GetProperty("urgency").GetString());
        Assert.Equal("3", body.GetProperty("impact").GetString());
    }

    [Fact]
    public async Task CreateTicketAsync_OnAnErrorResponse_ThrowsNamingTheProviderAndTheStatusCode()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("no access") });
        var client = Resolve(handler, Target("Zammad", fields: new() { ["RequesterEmail"] = "automation@example.com" }, secrets: new() { ["ApiToken"] = "token" }));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => client.CreateTicketAsync(new ServiceDeskTicket("Subject", "Description", ServiceDeskUrgency.Normal), TestContext.Current.CancellationToken));

        Assert.Contains("Zammad ticket creation failed (403)", exception.Message, StringComparison.Ordinal);
        Assert.Contains("no access", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_ForAProviderWithNoClient_ReturnsANoOpClientRatherThanThrowing()
    {
        var resolver = new ServiceDeskClientResolver(new StubHttpClientFactory(new HttpClient()), new ServiceDeskAuthenticator(new StubHttpClientFactory(new HttpClient())));

        var client = resolver.Resolve(Target("NotAProvider"));

        Assert.NotNull(client);
    }

    private static IServiceDeskClient Resolve(HttpMessageHandler handler, ServiceDeskTarget target)
    {
        var httpClientFactory = new StubHttpClientFactory(new HttpClient(handler));
        var resolver = new ServiceDeskClientResolver(httpClientFactory, new ServiceDeskAuthenticator(httpClientFactory));

        return resolver.Resolve(target);
    }

    private static ServiceDeskTarget Target(string providerKey, Dictionary<string, string>? fields = null, Dictionary<string, string>? secrets = null) => new()
    {
        Id = "a",
        ProviderKey = providerKey,
        BaseUrl = new Uri("https://desk.example.com/"),
        Fields = fields ?? [],
        Secrets = secrets ?? []
    };

    [Fact]
    public async Task ZammadClient_ClosesATicketWithTheClosingNoteAsAnArticle()
    {
        var handler = new CapturingHttpMessageHandler();
        var client = Resolve(handler, Target("Zammad", secrets: new() { ["ApiToken"] = "token" }));

        Assert.True(client.CanCloseTickets);

        await client.CloseTicketAsync("123", "Renewal succeeded.", TestContext.Current.CancellationToken);

        Assert.Equal("https://desk.example.com/api/v1/tickets/123", handler.RequestUri?.ToString());
        Assert.Equal(4, handler.BodyElement.GetProperty("state_id").GetInt32());
        Assert.Equal("Renewal succeeded.", handler.BodyElement.GetProperty("article").GetProperty("body").GetString());
    }

    [Fact]
    public async Task ServiceNowClient_ResolvesTheIncidentRatherThanClosingItOutright()
    {
        var handler = new CapturingHttpMessageHandler();
        var client = Resolve(handler, Target("ServiceNow", fields: new() { ["Username"] = "svc" }, secrets: new() { ["Password"] = "pw" }));

        Assert.True(client.CanCloseTickets);

        await client.CloseTicketAsync("sys-id-1", "Renewal succeeded.", TestContext.Current.CancellationToken);

        Assert.Equal("https://desk.example.com/api/now/table/incident/sys-id-1", handler.RequestUri?.ToString());
        Assert.Equal("6", handler.BodyElement.GetProperty("state").GetString());
        Assert.Equal("Renewal succeeded.", handler.BodyElement.GetProperty("close_notes").GetString());
    }

    private sealed class StubHttpClientFactory(HttpClient httpClient) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => httpClient;
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responseFactory(request));
    }

    private sealed class CapturingHttpMessageHandler : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }

        public string? AuthorizationScheme { get; private set; }

        public string? AuthorizationParameter { get; private set; }

        public string Body { get; private set; } = "{}";

        public JsonElement BodyElement => JsonDocument.Parse(Body).RootElement;

        public List<string> Requests { get; } = [];

        public string? DecodedBasicCredentials =>
            AuthorizationParameter is null ? null : System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(AuthorizationParameter));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add($"{request.Method} {request.RequestUri}");

            // Zammad's current-user lookup — answered rather than captured, so the ticket request
            // that follows it is the one the assertions see.
            if (request.Method == HttpMethod.Get)
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"id": 42}""") };
            }

            RequestUri = request.RequestUri;
            AuthorizationScheme = request.Headers.Authorization?.Scheme;
            AuthorizationParameter = request.Headers.Authorization?.Parameter;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(HttpStatusCode.Created);
        }
    }
}
