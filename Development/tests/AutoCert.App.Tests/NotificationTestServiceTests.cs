using System.Net;

using AutoCert.App.Models;
using AutoCert.App.Notifications;
using AutoCert.App.Options;

using Microsoft.Extensions.Options;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class NotificationTestServiceTests
{
    private static readonly Uri s_endpoint = new("https://hooks.example.com/secret-token-in-the-path");

    [Fact]
    public async Task TestAsync_WithAnUnknownChannel_Fails()
    {
        var result = await CreateService().TestAsync(new NotificationTestRequest { Channel = "pigeon" });

        Assert.False(result.Ok);
        Assert.Contains("pigeon", result.Message, StringComparison.Ordinal);
    }

    // Webhooks

    [Fact]
    public async Task TestAsync_ForAWebhookTargetThatIsNotRunning_SaysToRestartTheApp()
    {
        var result = await CreateService().TestAsync(new NotificationTestRequest { Channel = "webhook", Id = "missing" });

        Assert.False(result.Ok);
        Assert.Contains("restart", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TestAsync_ForAWebhook_PostsATestPayloadAndReportsSuccess()
    {
        var handler = new StubHandler(HttpStatusCode.OK);
        var service = CreateService(webhook: new WebhookOptions { Targets = [new WebhookTarget { Id = "w1", Endpoint = s_endpoint }] }, handler: handler);

        var result = await service.TestAsync(new NotificationTestRequest { Channel = "webhook", Id = "w1" });

        Assert.True(result.Ok);
        Assert.Equal(s_endpoint, handler.RequestUri);
        Assert.Contains("test", handler.Body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TestAsync_ForAWebhookThatIsRejected_ReportsTheStatusWithoutLeakingTheEndpoint()
    {
        var service = CreateService(
            webhook: new WebhookOptions { Targets = [new WebhookTarget { Id = "w1", Endpoint = s_endpoint }] },
            handler: new StubHandler(HttpStatusCode.NotFound, "no such webhook"));

        var result = await service.TestAsync(new NotificationTestRequest { Channel = "webhook", Id = "w1" });

        Assert.False(result.Ok);
        Assert.Contains("404", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-token", result.Message, StringComparison.Ordinal);
    }

    // Service desk

    [Fact]
    public async Task TestAsync_ForAServiceDesk_CreatesATicketAndClosesItAgain()
    {
        var client = new FakeServiceDeskClient { CanCloseTickets = true };
        var service = CreateService(serviceDesk: ServiceDesk("sd1"), client: client);

        var result = await service.TestAsync(new NotificationTestRequest { Channel = "serviceDesk", Id = "sd1" });

        Assert.True(result.Ok);
        Assert.Single(client.Created);
        Assert.Equal(["ticket-1"], client.Closed);
        Assert.Contains("closed", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TestAsync_ForAServiceDeskThatCannotCloseTickets_SaysToCloseItByHand()
    {
        var client = new FakeServiceDeskClient { CanCloseTickets = false };
        var service = CreateService(serviceDesk: ServiceDesk("sd1"), client: client);

        var result = await service.TestAsync(new NotificationTestRequest { Channel = "serviceDesk", Id = "sd1" });

        Assert.True(result.Ok);
        Assert.Empty(client.Closed);
        Assert.Contains("by hand", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TestAsync_WhenTheServiceDeskThrows_ReportsTheErrorInsteadOfThrowing()
    {
        var client = new FakeServiceDeskClient { CreateError = new HttpRequestException("Zammad answered 500") };
        var service = CreateService(serviceDesk: ServiceDesk("sd1"), client: client);

        var result = await service.TestAsync(new NotificationTestRequest { Channel = "serviceDesk", Id = "sd1" });

        Assert.False(result.Ok);
        Assert.Contains("500", result.Message, StringComparison.Ordinal);
    }

    // E-mail

    [Fact]
    public async Task TestAsync_WhenTheEmailChannelIsOff_Fails()
    {
        var sender = new FakeEmailSender();
        var service = CreateService(email: new EmailOptions { Provider = EmailProvider.None }, sender: sender);

        var result = await service.TestAsync(new NotificationTestRequest { Channel = "email" });

        Assert.False(result.Ok);
        Assert.Empty(sender.Sent);
    }

    [Fact]
    public async Task TestAsync_ForAnEmailGroup_SendsOnlyToThatGroupsRecipients()
    {
        var sender = new FakeEmailSender();
        var service = CreateService(email: Email(), sender: sender);

        var result = await service.TestAsync(new NotificationTestRequest { Channel = "email", Id = "ops" });

        Assert.True(result.Ok);
        Assert.Equal(["ops@example.com"], Assert.Single(sender.Sent));
    }

    [Fact]
    public async Task TestAsync_ForAnEmailChannelWithoutAGroupId_SendsToEveryRecipientOnce()
    {
        var sender = new FakeEmailSender();
        var service = CreateService(email: Email(), sender: sender);

        var result = await service.TestAsync(new NotificationTestRequest { Channel = "email" });

        Assert.True(result.Ok);
        Assert.Equal(["ops@example.com", "boss@example.com"], Assert.Single(sender.Sent));
    }

    [Fact]
    public async Task TestAsync_WhenTheEmailSenderThrows_ReportsTheError()
    {
        var sender = new FakeEmailSender { Error = new InvalidOperationException("Mail.Send is not granted") };
        var service = CreateService(email: Email(), sender: sender);

        var result = await service.TestAsync(new NotificationTestRequest { Channel = "email", Id = "ops" });

        Assert.False(result.Ok);
        Assert.Contains("Mail.Send", result.Message, StringComparison.Ordinal);
    }

    private static ServiceDeskOptions ServiceDesk(string id) =>
        new() { Targets = [new ServiceDeskTarget { Id = id, ProviderKey = "Zammad", BaseUrl = new Uri("https://desk.example.com/") }] };

    private static EmailOptions Email() => new()
    {
        Provider = EmailProvider.Smtp,
        RecipientGroups =
        [
            new EmailRecipientGroup { Id = "ops", Recipients = ["ops@example.com"] },
            new EmailRecipientGroup { Id = "boss", Recipients = ["boss@example.com", "OPS@example.com"] }
        ]
    };

    private static NotificationTestService CreateService(
        WebhookOptions? webhook = null,
        ServiceDeskOptions? serviceDesk = null,
        EmailOptions? email = null,
        StubHandler? handler = null,
        FakeServiceDeskClient? client = null,
        FakeEmailSender? sender = null) =>
        new(
            Microsoft.Extensions.Options.Options.Create(webhook ?? new WebhookOptions()),
            Microsoft.Extensions.Options.Options.Create(serviceDesk ?? new ServiceDeskOptions()),
            Microsoft.Extensions.Options.Options.Create(email ?? new EmailOptions()),
            new StubBuilderResolver(),
            new StubHttpClientFactory(handler ?? new StubHandler(HttpStatusCode.OK)),
            new FakeClientResolver(client ?? new FakeServiceDeskClient()),
            sender ?? new FakeEmailSender());

    private sealed class StubBuilderResolver : IWebhookPayloadBuilderResolver
    {
        public IWebhookPayloadBuilder Resolve(WebhookTarget target) => new StubBuilder();
    }

    private sealed class StubBuilder : IWebhookPayloadBuilder
    {
        public object BuildCompleted(string certificateName, DateTimeOffset? expirationDate, IEnumerable<string> dnsNames, string acmeEndpoint) => new { };

        public object BuildFailed(string certificateName, IEnumerable<string> dnsNames) => new { };

        public object BuildUpdateAvailable(string currentVersion, string latestVersion) => new { };

        public object BuildCredentialRotated(string displayName, string objectId, DateTimeOffset? newExpiresAtUtc) => new { };

        public object BuildCredentialRotationFailed(string displayName, string objectId, string error) => new { };

        public object BuildTest(string message) => new { message = $"test: {message}" };

        public object BuildAutomationFailed(string certificateName, string targetType, string targetName, string error) => new { };
    }

    private sealed class StubHandler(HttpStatusCode status, string body = "") : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }

        public string Body { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            Body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }

    private sealed class StubHttpClientFactory(StubHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class FakeServiceDeskClient : IServiceDeskClient
    {
        public List<ServiceDeskTicket> Created { get; } = [];

        public List<string> Closed { get; } = [];

        public Exception? CreateError { get; init; }

        public bool CanCloseTickets { get; set; }

        public Task<string?> CreateTicketAsync(ServiceDeskTicket ticket, CancellationToken cancellationToken = default)
        {
            if (CreateError is not null)
            {
                throw CreateError;
            }

            Created.Add(ticket);

            return Task.FromResult<string?>($"ticket-{Created.Count}");
        }

        public Task CloseTicketAsync(string ticketId, string note, CancellationToken cancellationToken = default)
        {
            Closed.Add(ticketId);

            return Task.CompletedTask;
        }
    }

    private sealed class FakeClientResolver(FakeServiceDeskClient client) : IServiceDeskClientResolver
    {
        public IServiceDeskClient Resolve(ServiceDeskTarget target) => client;
    }

    private sealed class FakeEmailSender : IEmailSender
    {
        public List<string[]> Sent { get; } = [];

        public Exception? Error { get; init; }

        public Task SendAsync(string subject, string body, IReadOnlyList<string> recipients, CancellationToken cancellationToken = default)
        {
            if (Error is not null)
            {
                throw Error;
            }

            Sent.Add([.. recipients]);

            return Task.CompletedTask;
        }
    }
}
