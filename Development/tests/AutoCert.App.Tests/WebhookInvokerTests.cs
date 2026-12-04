using System.Net;
using System.Text.Json;

using AutoCert.App.Notifications;
using AutoCert.App.Options;

using Microsoft.Extensions.Logging.Abstractions;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class WebhookInvokerTests
{
    [Fact]
    public async Task SendCompletedEventAsync_WithFailureResponse_DoesNotThrow()
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway)
        {
            Content = new StringContent("temporary failure")
        }));
        var invoker = CreateInvoker(httpClient, new StubWebhookPayloadBuilder());

        await invoker.SendCompletedEventAsync(
            "example-com",
            DateTimeOffset.Parse("2026-07-01T00:00:00Z"),
            ["example.com"],
            "acme.example");
    }

    [Fact]
    public async Task SendCompletedEventAsync_WhenPostThrows_DoesNotThrow()
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler(_ => throw new HttpRequestException("network unavailable")));
        var invoker = CreateInvoker(httpClient, new StubWebhookPayloadBuilder());

        await invoker.SendCompletedEventAsync(
            "example-com",
            DateTimeOffset.Parse("2026-07-01T00:00:00Z"),
            ["example.com"],
            "acme.example");
    }

    [Fact]
    public async Task SendFailedEventAsync_WhenPayloadBuilderThrows_DoesNotThrow()
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var invoker = CreateInvoker(httpClient, new ThrowingWebhookPayloadBuilder());

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);
    }

    [Fact]
    public async Task SendCompletedEventAsync_PostsJsonBody()
    {
        using var handler = new CapturingHttpMessageHandler();
        using var httpClient = new HttpClient(handler);
        var invoker = CreateInvoker(httpClient, new StubWebhookPayloadBuilder());

        await invoker.SendCompletedEventAsync(
            "example-com",
            DateTimeOffset.Parse("2026-07-01T00:00:00Z"),
            ["example.com"],
            "acme.example");

        Assert.Equal("application/json", handler.ContentType);
        Assert.NotNull(handler.Body);

        using var body = JsonDocument.Parse(handler.Body);
        Assert.Equal("example-com", body.RootElement.GetProperty("certificateName").GetString());
    }

    [Fact]
    public async Task SendCompletedEventAsync_WhenCompletedEventDisabled_DoesNotPost()
    {
        var requestCount = 0;
        using var httpClient = new HttpClient(new StubHttpMessageHandler(_ =>
        {
            requestCount++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));
        var invoker = CreateInvoker(httpClient, new ThrowingWebhookPayloadBuilder(), WebhookEvents.Failed);

        await invoker.SendCompletedEventAsync(
            "example-com",
            DateTimeOffset.Parse("2026-07-01T00:00:00Z"),
            ["example.com"],
            "acme.example");

        Assert.Equal(0, requestCount);
    }

    [Fact]
    public async Task SendFailedEventAsync_WhenOnlyFailedEventEnabled_Posts()
    {
        var requestCount = 0;
        using var httpClient = new HttpClient(new StubHttpMessageHandler(_ =>
        {
            requestCount++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));
        var invoker = CreateInvoker(httpClient, new StubWebhookPayloadBuilder(), WebhookEvents.Failed);

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);

        Assert.Equal(1, requestCount);
    }

    [Fact]
    public async Task SendFailedEventAsync_WithMultipleTargets_PostsToEachMatchingTargetOnly()
    {
        var postedEndpoints = new List<Uri?>();
        using var httpClient = new HttpClient(new StubHttpMessageHandler(request =>
        {
            postedEndpoints.Add(request.RequestUri);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));

        var invoker = new WebhookInvoker(
            new StubPayloadBuilderResolver(new StubWebhookPayloadBuilder()),
            new StubHttpClientFactory(httpClient),
            Microsoft.Extensions.Options.Options.Create(new WebhookOptions
            {
                Targets =
                [
                    new WebhookTarget { Id = "a", Endpoint = new Uri("https://a.example/"), Events = WebhookEvents.Failed },
                    new WebhookTarget { Id = "b", Endpoint = new Uri("https://b.example/"), Events = WebhookEvents.Completed },
                    new WebhookTarget { Id = "c", Endpoint = new Uri("https://c.example/"), Events = WebhookEvents.Failed | WebhookEvents.Completed },
                ]
            }),
            NullLogger<WebhookInvoker>.Instance);

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);

        Assert.Equal(2, postedEndpoints.Count);
        Assert.Contains(new Uri("https://a.example/"), postedEndpoints);
        Assert.Contains(new Uri("https://c.example/"), postedEndpoints);
    }

    [Fact]
    public async Task SendUpdateAvailableEventAsync_PostsJsonBody()
    {
        using var handler = new CapturingHttpMessageHandler();
        using var httpClient = new HttpClient(handler);
        var invoker = CreateInvoker(httpClient, new StubWebhookPayloadBuilder());

        await invoker.SendUpdateAvailableEventAsync("1.0.0", "1.1.0");

        Assert.Equal("application/json", handler.ContentType);
        Assert.NotNull(handler.Body);

        using var body = JsonDocument.Parse(handler.Body);
        Assert.Equal("1.1.0", body.RootElement.GetProperty("latestVersion").GetString());
    }

    [Fact]
    public async Task SendUpdateAvailableEventAsync_WhenUpdateAvailableEventDisabled_DoesNotPost()
    {
        var requestCount = 0;
        using var httpClient = new HttpClient(new StubHttpMessageHandler(_ =>
        {
            requestCount++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));
        var invoker = CreateInvoker(httpClient, new ThrowingWebhookPayloadBuilder(), WebhookEvents.Completed | WebhookEvents.Failed);

        await invoker.SendUpdateAvailableEventAsync("1.0.0", "1.1.0");

        Assert.Equal(0, requestCount);
    }

    private static WebhookInvoker CreateInvoker(HttpClient httpClient, IWebhookPayloadBuilder payloadBuilder, WebhookEvents events = WebhookEvents.All)
    {
        return new WebhookInvoker(
            new StubPayloadBuilderResolver(payloadBuilder),
            new StubHttpClientFactory(httpClient),
            Microsoft.Extensions.Options.Options.Create(new WebhookOptions
            {
                Endpoint = new Uri("https://webhook.example/"),
                Events = events
            }),
            NullLogger<WebhookInvoker>.Instance);
    }

    private sealed class StubHttpClientFactory(HttpClient httpClient) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => httpClient;
    }

    private sealed class StubPayloadBuilderResolver(IWebhookPayloadBuilder builder) : IWebhookPayloadBuilderResolver
    {
        public IWebhookPayloadBuilder Resolve(WebhookTarget target) => builder;
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(responseFactory(request));
        }
    }

    private sealed class CapturingHttpMessageHandler : HttpMessageHandler
    {
        public string? Body { get; private set; }

        public string? ContentType { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            ContentType = request.Content.Headers.ContentType?.MediaType;

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class StubWebhookPayloadBuilder : IWebhookPayloadBuilder
    {
        public object BuildCompleted(string certificateName, DateTimeOffset? expirationDate, IEnumerable<string> dnsNames, string acmeEndpoint)
        {
            return new
            {
                certificateName,
                expirationDate,
                dnsNames,
                acmeEndpoint
            };
        }

        public object BuildFailed(string certificateName, IEnumerable<string> dnsNames)
        {
            return new
            {
                certificateName,
                dnsNames
            };
        }

        public object BuildUpdateAvailable(string currentVersion, string latestVersion)
        {
            return new
            {
                currentVersion,
                latestVersion
            };
        }

        public object BuildCredentialRotated(string displayName, string objectId, DateTimeOffset? newExpiresAtUtc)
        {
            return new
            {
                displayName,
                objectId,
                newExpiresAtUtc
            };
        }

        public object BuildCredentialRotationFailed(string displayName, string objectId, string error)
        {
            return new
            {
                displayName,
                objectId,
                error
            };
        }

        public object BuildTest(string message)
        {
            return new { message };
        }

        public object BuildAutomationFailed(string certificateName, string targetType, string targetName, string error)
        {
            return new
            {
                certificateName,
                targetType,
                targetName,
                error
            };
        }
    }

    private sealed class ThrowingWebhookPayloadBuilder : IWebhookPayloadBuilder
    {
        public object BuildCompleted(string certificateName, DateTimeOffset? expirationDate, IEnumerable<string> dnsNames, string acmeEndpoint)
        {
            throw new InvalidOperationException("payload failed");
        }

        public object BuildFailed(string certificateName, IEnumerable<string> dnsNames)
        {
            throw new InvalidOperationException("payload failed");
        }

        public object BuildUpdateAvailable(string currentVersion, string latestVersion)
        {
            throw new InvalidOperationException("payload failed");
        }

        public object BuildCredentialRotated(string displayName, string objectId, DateTimeOffset? newExpiresAtUtc)
        {
            throw new InvalidOperationException("payload failed");
        }

        public object BuildCredentialRotationFailed(string displayName, string objectId, string error)
        {
            throw new InvalidOperationException("payload failed");
        }

        public object BuildTest(string message)
        {
            throw new InvalidOperationException("payload failed");
        }

        public object BuildAutomationFailed(string certificateName, string targetType, string targetName, string error)
        {
            throw new InvalidOperationException("payload failed");
        }
    }
}
