using System.Net;
using System.Text;
using System.Text.Json;

using AutoCert.App.Notifications;
using AutoCert.App.Options;
using AutoCert.App.Settings;

using Xunit;

namespace AutoCert.App.Tests;

/// <summary>
/// Phase 44 Part E: the providers added on top of the catalog. Asserts the request each one puts
/// on the wire — path, credentials and body mapping — plus the ticket id it reads back and how it
/// closes a ticket again.
/// </summary>
public sealed class ServiceDeskProviderClientTests
{
    [Fact]
    public async Task Jira_RaisesARequestAgainstTheConfiguredServiceDeskAndRequestType()
    {
        var handler = new CapturingHttpMessageHandler("""{"issueId":"10001","issueKey":"SUP-42"}""");
        var client = Resolve(handler, Target("Jira",
            fields: new() { ["Username"] = "bot@example.com", ["ServiceDeskId"] = "3", ["RequestTypeId"] = "17" },
            secrets: new() { ["ApiToken"] = "jira-token" }));

        var ticketId = await client.CreateTicketAsync(Ticket(ServiceDeskUrgency.High), TestContext.Current.CancellationToken);

        Assert.Equal("https://desk.example.com/rest/servicedeskapi/request", handler.RequestUri?.ToString());
        Assert.Equal("bot@example.com:jira-token", handler.DecodedBasicCredentials);
        Assert.Equal("3", handler.BodyElement.GetProperty("serviceDeskId").GetString());
        Assert.Equal("17", handler.BodyElement.GetProperty("requestTypeId").GetString());
        Assert.Equal("Subject", handler.BodyElement.GetProperty("requestFieldValues").GetProperty("summary").GetString());

        // The human-facing issue key is preferred over the numeric id.
        Assert.Equal("SUP-42", ticketId);
    }

    [Fact]
    public void Jira_WithoutAResolveTransition_ReportsThatItCannotCloseTickets()
    {
        var client = Resolve(new CapturingHttpMessageHandler("{}"), Target("Jira",
            fields: new() { ["Username"] = "bot@example.com", ["ServiceDeskId"] = "3", ["RequestTypeId"] = "17" },
            secrets: new() { ["ApiToken"] = "t" }));

        Assert.False(client.CanCloseTickets);
    }

    [Fact]
    public async Task Jira_WithAResolveTransition_ExecutesThatTransitionWithAnAdfComment()
    {
        var handler = new CapturingHttpMessageHandler("{}");
        var client = Resolve(handler, Target("Jira",
            fields: new() { ["Username"] = "bot@example.com", ["ServiceDeskId"] = "3", ["RequestTypeId"] = "17", ["ResolveTransitionId"] = "31" },
            secrets: new() { ["ApiToken"] = "t" }));

        Assert.True(client.CanCloseTickets);

        await client.CloseTicketAsync("SUP-42", "All good now.", TestContext.Current.CancellationToken);

        Assert.Equal("https://desk.example.com/rest/api/3/issue/SUP-42/transitions", handler.RequestUri?.ToString());
        Assert.Equal("31", handler.BodyElement.GetProperty("transition").GetProperty("id").GetString());

        // Jira Cloud v3 rejects a plain string comment body — it has to be Atlassian Document Format.
        var comment = handler.BodyElement.GetProperty("update").GetProperty("comment")[0].GetProperty("add").GetProperty("body");
        Assert.Equal("doc", comment.GetProperty("type").GetString());
        Assert.Equal("All good now.", comment.GetProperty("content")[0].GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Zendesk_PostsTheTicketWithTheEmailTokenCredentialsAndReadsTheWrappedId()
    {
        var handler = new CapturingHttpMessageHandler("""{"ticket":{"id":4711}}""");
        var client = Resolve(handler, Target("Zendesk",
            fields: new() { ["Username"] = "agent@example.com" },
            secrets: new() { ["ApiToken"] = "zendesk-token" }));

        var ticketId = await client.CreateTicketAsync(Ticket(ServiceDeskUrgency.High), TestContext.Current.CancellationToken);

        Assert.Equal("https://desk.example.com/api/v2/tickets.json", handler.RequestUri?.ToString());
        Assert.Equal("agent@example.com/token:zendesk-token", handler.DecodedBasicCredentials);

        var ticket = handler.BodyElement.GetProperty("ticket");

        Assert.Equal("Subject", ticket.GetProperty("subject").GetString());
        Assert.Equal("high", ticket.GetProperty("priority").GetString());
        Assert.False(ticket.GetProperty("comment").GetProperty("public").GetBoolean());
        Assert.Equal("4711", ticketId);
    }

    [Fact]
    public async Task Zendesk_ClosesATicketAsSolved()
    {
        var handler = new CapturingHttpMessageHandler("{}");
        var client = Resolve(handler, Target("Zendesk", fields: new() { ["Username"] = "a@b.c" }, secrets: new() { ["ApiToken"] = "t" }));

        await client.CloseTicketAsync("4711", "Resolved.", TestContext.Current.CancellationToken);

        Assert.Equal("https://desk.example.com/api/v2/tickets/4711.json", handler.RequestUri?.ToString());
        Assert.Equal("solved", handler.BodyElement.GetProperty("ticket").GetProperty("status").GetString());
    }

    [Fact]
    public async Task Freshservice_SendsTheApiKeyAsTheBasicUsernameAndIdentifiesTheRequester()
    {
        var handler = new CapturingHttpMessageHandler("""{"ticket":{"id":88}}""");
        var client = Resolve(handler, Target("Freshservice",
            fields: new() { ["RequesterEmail"] = "ops@example.com" },
            secrets: new() { ["ApiKey"] = "fresh-key" }));

        var ticketId = await client.CreateTicketAsync(Ticket(ServiceDeskUrgency.Low), TestContext.Current.CancellationToken);

        Assert.Equal("https://desk.example.com/api/v2/tickets", handler.RequestUri?.ToString());
        Assert.Equal("fresh-key:X", handler.DecodedBasicCredentials);
        Assert.Equal("ops@example.com", handler.BodyElement.GetProperty("email").GetString());
        Assert.Equal(1, handler.BodyElement.GetProperty("priority").GetInt32());
        Assert.Equal(2, handler.BodyElement.GetProperty("status").GetInt32());
        Assert.Equal("88", ticketId);
    }

    [Fact]
    public async Task Freshdesk_SharesTheFreshserviceClientAndReadsAnUnwrappedId()
    {
        var handler = new CapturingHttpMessageHandler("""{"id":99}""");
        var client = Resolve(handler, Target("Freshdesk",
            fields: new() { ["RequesterEmail"] = "ops@example.com" },
            secrets: new() { ["ApiKey"] = "fresh-key" }));

        Assert.Equal("99", await client.CreateTicketAsync(Ticket(ServiceDeskUrgency.Normal), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Topdesk_PostsAnIncidentWithTheConfiguredCallerAndTruncatesTheTitle()
    {
        var handler = new CapturingHttpMessageHandler("""{"id":"f1d2","number":"I2409-001"}""");
        var client = Resolve(handler, Target("Topdesk",
            fields: new() { ["Username"] = "operator", ["CallerId"] = "caller-uuid", ["OperatorGroupId"] = "group-uuid" },
            secrets: new() { ["Password"] = "app-password" }));

        var longSubject = new string('x', 120);
        var ticketId = await client.CreateTicketAsync(new ServiceDeskTicket(longSubject, "Description", ServiceDeskUrgency.High), TestContext.Current.CancellationToken);

        Assert.Equal("https://desk.example.com/tas/api/incidents", handler.RequestUri?.ToString());
        Assert.Equal("operator:app-password", handler.DecodedBasicCredentials);

        // briefDescription is capped at 80 characters by TOPdesk, which rejects longer outright.
        Assert.Equal(80, handler.BodyElement.GetProperty("briefDescription").GetString()!.Length);
        Assert.Equal("caller-uuid", handler.BodyElement.GetProperty("caller").GetProperty("id").GetString());
        Assert.Equal("group-uuid", handler.BodyElement.GetProperty("operatorGroup").GetProperty("id").GetString());
        Assert.Equal("f1d2", ticketId);
    }

    [Fact]
    public void Topdesk_WithoutAClosedStatus_ReportsThatItCannotCloseTickets()
    {
        var client = Resolve(new CapturingHttpMessageHandler("{}"), Target("Topdesk",
            fields: new() { ["Username"] = "operator", ["CallerId"] = "caller-uuid" },
            secrets: new() { ["Password"] = "pw" }));

        Assert.False(client.CanCloseTickets);
    }

    [Fact]
    public async Task GenericRest_RendersTheConfiguredTemplateAndSendsTheConfiguredHeader()
    {
        var handler = new CapturingHttpMessageHandler("""{"reference":"REQ-7"}""");
        var client = Resolve(handler, Target("GenericRest",
            fields: new()
            {
                ["TicketPath"] = "v1/incidents",
                ["BodyTemplate"] = """{"title": "{{subject}}", "body": "{{description}}", "severity": "{{urgency}}"}""",
                ["TicketIdProperty"] = "reference",
                ["AuthHeaderName"] = "X-Api-Key"
            },
            secrets: new() { ["AuthHeaderValue"] = "secret-key" }));

        var ticketId = await client.CreateTicketAsync(Ticket(ServiceDeskUrgency.High), TestContext.Current.CancellationToken);

        Assert.Equal("https://desk.example.com/v1/incidents", handler.RequestUri?.ToString());
        Assert.Equal("secret-key", handler.GetHeader("X-Api-Key"));
        Assert.Equal("Subject", handler.BodyElement.GetProperty("title").GetString());
        Assert.Equal("Description", handler.BodyElement.GetProperty("body").GetString());
        Assert.Equal("High", handler.BodyElement.GetProperty("severity").GetString());
        Assert.Equal("REQ-7", ticketId);
    }

    [Fact]
    public async Task GenericRest_EscapesSubstitutedValuesSoTheyCannotBreakTheTemplate()
    {
        var handler = new CapturingHttpMessageHandler("{}");
        var client = Resolve(handler, Target("GenericRest",
            fields: new()
            {
                ["TicketPath"] = "v1/incidents",
                ["BodyTemplate"] = """{"title": "{{subject}}", "body": "{{description}}"}"""
            },
            secrets: new() { ["AuthHeaderValue"] = "k" }));

        // A quote and a newline in the certificate name would corrupt the JSON if substituted raw.
        var hostile = new ServiceDeskTicket("say \"hello\"", "line one\nline two\\end", ServiceDeskUrgency.Normal);

        await client.CreateTicketAsync(hostile, TestContext.Current.CancellationToken);

        Assert.Equal("say \"hello\"", handler.BodyElement.GetProperty("title").GetString());
        Assert.Equal("line one\nline two\\end", handler.BodyElement.GetProperty("body").GetString());
    }

    [Fact]
    public async Task GenericRest_WithACloseTemplate_SubstitutesTheTicketIdIntoBothPathAndBody()
    {
        var handler = new CapturingHttpMessageHandler("{}");
        var client = Resolve(handler, Target("GenericRest",
            fields: new()
            {
                ["TicketPath"] = "v1/incidents",
                ["BodyTemplate"] = "{}",
                ["ClosePath"] = "v1/incidents/{{ticketId}}/close",
                ["CloseBodyTemplate"] = """{"note": "{{note}}"}"""
            },
            secrets: new() { ["AuthHeaderValue"] = "k" }));

        Assert.True(client.CanCloseTickets);

        await client.CloseTicketAsync("REQ-7", "Fixed.", TestContext.Current.CancellationToken);

        Assert.Equal("https://desk.example.com/v1/incidents/REQ-7/close", handler.RequestUri?.ToString());
        Assert.Equal("Fixed.", handler.BodyElement.GetProperty("note").GetString());
    }

    [Fact]
    public void GenericRest_WithoutACloseTemplate_ReportsThatItCannotCloseTickets()
    {
        var client = Resolve(new CapturingHttpMessageHandler("{}"), Target("GenericRest",
            fields: new() { ["TicketPath"] = "v1/incidents", ["BodyTemplate"] = "{}" },
            secrets: new() { ["AuthHeaderValue"] = "k" }));

        Assert.False(client.CanCloseTickets);
    }

    [Fact]
    public async Task CreateTicketAsync_WhenTheProviderReturnsNoParsableId_StillSucceeds()
    {
        var handler = new CapturingHttpMessageHandler("not json at all");
        var client = Resolve(handler, Target("Zammad", fields: new() { ["RequesterEmail"] = "automation@example.com" }, secrets: new() { ["ApiToken"] = "t" }));

        Assert.Null(await client.CreateTicketAsync(Ticket(ServiceDeskUrgency.Normal), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void EveryCatalogProviderHasAClient()
    {
        var httpClientFactory = new StubHttpClientFactory(new HttpClient());
        var resolver = new ServiceDeskClientResolver(httpClientFactory, new ServiceDeskAuthenticator(httpClientFactory));

        // Guards against a catalog entry being added without its client: every provider the
        // settings UI offers has to actually be able to open a ticket.
        foreach (var descriptor in ServiceDeskProviderCatalog.All)
        {
            Assert.False(
                resolver.Resolve(Target(descriptor.Key)).GetType().Name.StartsWith("Null", StringComparison.Ordinal),
                $"{descriptor.Key} is in the catalog but has no IServiceDeskClient.");
        }
    }

    [Fact]
    public void EveryCatalogSecretFieldIsMarkedSecret()
    {
        // A credential field that is not marked IsSecret would be echoed back to the browser and
        // stored in the target list rather than its own app setting.
        string[] credentialNames = ["Password", "ApiToken", "ApiKey", "ClientSecret", "AuthHeaderValue"];

        foreach (var descriptor in ServiceDeskProviderCatalog.All)
        {
            foreach (var field in descriptor.Fields.Where(field => credentialNames.Contains(field.Name)))
            {
                Assert.True(field.IsSecret, $"{descriptor.Key}.{field.Name} holds a credential but is not marked secret.");
            }
        }
    }

    private static ServiceDeskTicket Ticket(ServiceDeskUrgency urgency) => new("Subject", "Description", urgency);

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

    private sealed class StubHttpClientFactory(HttpClient httpClient) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => httpClient;
    }

    private sealed class CapturingHttpMessageHandler(string responseBody) : HttpMessageHandler
    {
        private readonly Dictionary<string, string> _headers = new(StringComparer.OrdinalIgnoreCase);

        public Uri? RequestUri { get; private set; }

        public string Body { get; private set; } = "{}";

        public JsonElement BodyElement => JsonDocument.Parse(Body).RootElement;

        public string? AuthorizationParameter { get; private set; }

        public string? DecodedBasicCredentials =>
            AuthorizationParameter is null ? null : Encoding.UTF8.GetString(Convert.FromBase64String(AuthorizationParameter));

        public string? GetHeader(string name) => _headers.GetValueOrDefault(name);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            AuthorizationParameter = request.Headers.Authorization?.Parameter;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);

            foreach (var header in request.Headers)
            {
                _headers[header.Key] = string.Join(",", header.Value);
            }

            return new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent(responseBody, Encoding.UTF8, "application/json") };
        }
    }
}
