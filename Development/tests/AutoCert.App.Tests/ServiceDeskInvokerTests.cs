using System.Collections.Concurrent;

using AutoCert.App.Notifications;
using AutoCert.App.Options;

using Microsoft.Extensions.Logging.Abstractions;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class ServiceDeskInvokerTests
{
    [Fact]
    public async Task SendCompletedEventAsync_WhenNoServiceDeskConfigured_DoesNotCreateTicket()
    {
        var resolver = new RecordingResolver();
        var invoker = CreateInvoker(resolver, provider: null);

        await invoker.SendCompletedEventAsync("example-com", DateTimeOffset.Parse("2026-07-01T00:00:00Z"), ["example.com"], "acme.example");

        Assert.Empty(resolver.Client.CreatedTickets);
    }

    [Fact]
    public async Task SendCompletedEventAsync_WhenCompletedEventDisabled_DoesNotCreateTicket()
    {
        var resolver = new RecordingResolver();
        var invoker = CreateInvoker(resolver, "ServiceNow", WebhookEvents.Failed);

        await invoker.SendCompletedEventAsync("example-com", DateTimeOffset.Parse("2026-07-01T00:00:00Z"), ["example.com"], "acme.example");

        Assert.Empty(resolver.Client.CreatedTickets);
    }

    [Fact]
    public async Task SendCompletedEventAsync_WhenConfigured_CreatesTicket()
    {
        var resolver = new RecordingResolver();
        var invoker = CreateInvoker(resolver, "ServiceNow");

        await invoker.SendCompletedEventAsync("example-com", DateTimeOffset.Parse("2026-07-01T00:00:00Z"), ["example.com"], "acme.example");

        var ticket = Assert.Single(resolver.Client.CreatedTickets);
        Assert.Contains("example-com", ticket.Subject);
        Assert.Equal(ServiceDeskUrgency.Low, ticket.Urgency);
    }

    [Fact]
    public async Task SendFailedEventAsync_WhenConfigured_CreatesHighUrgencyTicket()
    {
        var resolver = new RecordingResolver();
        var invoker = CreateInvoker(resolver, "Zammad");

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);

        var ticket = Assert.Single(resolver.Client.CreatedTickets);
        Assert.Equal(ServiceDeskUrgency.High, ticket.Urgency);
    }

    [Fact]
    public async Task SendFailedEventAsync_WhenClientThrows_DoesNotThrow()
    {
        var invoker = CreateInvoker(new ThrowingResolver(), "ServiceNow");

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);
    }

    // Phase 44 Part D — fan-out across several targets.

    [Fact]
    public async Task SendFailedEventAsync_WithSeveralTargets_CreatesATicketInEachOne()
    {
        var resolver = new RecordingResolver();
        var invoker = CreateInvoker(resolver, new InMemoryTicketRegistry(), Target("a", "Zammad"), Target("b", "ServiceNow"));

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);

        Assert.Equal(2, resolver.Client.CreatedTickets.Count);
        Assert.Equal(["a", "b"], resolver.ResolvedTargetIds.Distinct().Order());
    }

    [Fact]
    public async Task SendCompletedEventAsync_WithPerTargetEventMasks_OnlyNotifiesTheMatchingTargets()
    {
        var resolver = new RecordingResolver();
        var invoker = CreateInvoker(
            resolver,
            new InMemoryTicketRegistry(),
            Target("failures-only", "Zammad", WebhookEvents.Failed),
            Target("everything", "ServiceNow"));

        await invoker.SendCompletedEventAsync("example-com", null, ["example.com"], "acme.example");

        Assert.Single(resolver.Client.CreatedTickets);
    }

    [Fact]
    public async Task SendFailedEventAsync_WhenOneTargetThrows_StillNotifiesTheOthers()
    {
        var resolver = new PartiallyThrowingResolver("broken");
        var invoker = CreateInvoker(resolver, new InMemoryTicketRegistry(), Target("broken", "Zammad"), Target("working", "ServiceNow"));

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);

        Assert.Single(resolver.Client.CreatedTickets);
    }

    // Phase 44 Part G — ticket correlation: one ticket per problem, closed when it clears.

    [Fact]
    public async Task SendFailedEventAsync_WhenTheSameCertificateFailsAgain_DoesNotOpenASecondTicket()
    {
        var resolver = new RecordingResolver();
        var registry = new InMemoryTicketRegistry();
        var invoker = CreateInvoker(resolver, registry, Target("a", "Zammad"));

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);
        await invoker.SendFailedEventAsync("example-com", ["example.com"]);
        await invoker.SendFailedEventAsync("example-com", ["example.com"]);

        Assert.Single(resolver.Client.CreatedTickets);
    }

    [Fact]
    public async Task SendFailedEventAsync_ForADifferentCertificate_OpensItsOwnTicket()
    {
        var resolver = new RecordingResolver();
        var invoker = CreateInvoker(resolver, new InMemoryTicketRegistry(), Target("a", "Zammad"));

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);
        await invoker.SendFailedEventAsync("other-com", ["other.com"]);

        Assert.Equal(2, resolver.Client.CreatedTickets.Count);
    }

    [Fact]
    public async Task SendCompletedEventAsync_AfterAFailure_ClosesTheOpenTicketAndAllowsTheNextOne()
    {
        var resolver = new RecordingResolver();
        var registry = new InMemoryTicketRegistry();
        var invoker = CreateInvoker(resolver, registry, Target("a", "Zammad"));

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);
        await invoker.SendCompletedEventAsync("example-com", null, ["example.com"], "acme.example");

        // The failure ticket was closed in the remote system...
        var closed = Assert.Single(resolver.Client.ClosedTickets);
        Assert.Equal("ticket-1", closed.TicketId);
        Assert.Contains("closed automatically", closed.Note, StringComparison.Ordinal);

        // ...and the record is gone, so a later failure is reported rather than suppressed.
        await invoker.SendFailedEventAsync("example-com", ["example.com"]);

        Assert.Equal(3, resolver.Client.CreatedTickets.Count);
    }

    [Fact]
    public async Task SendCompletedEventAsync_WhenTheTargetIsNotSubscribedToCompleted_StillClearsTheOpenFailure()
    {
        // A target configured for failures only must still have its record cleared on success, or
        // it would suppress every future ticket for that certificate forever.
        var resolver = new RecordingResolver();
        var registry = new InMemoryTicketRegistry();
        var invoker = CreateInvoker(resolver, registry, Target("a", "Zammad", WebhookEvents.Failed));

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);
        await invoker.SendCompletedEventAsync("example-com", null, ["example.com"], "acme.example");

        Assert.Single(resolver.Client.CreatedTickets);
        Assert.Single(resolver.Client.ClosedTickets);

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);

        Assert.Equal(2, resolver.Client.CreatedTickets.Count);
    }

    [Fact]
    public async Task SendCompletedEventAsync_WhenTheProviderCannotCloseTickets_StillClearsTheRecord()
    {
        var resolver = new RecordingResolver { CanClose = false };
        var invoker = CreateInvoker(resolver, new InMemoryTicketRegistry(), Target("a", "Zammad"));

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);
        await invoker.SendCompletedEventAsync("example-com", null, ["example.com"], "acme.example");

        Assert.Empty(resolver.Client.ClosedTickets);

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);

        // 2 failures + 1 completed.
        Assert.Equal(3, resolver.Client.CreatedTickets.Count);
    }

    [Fact]
    public async Task SendCredentialRotatedEventAsync_AfterARotationFailure_ClosesThatTicket()
    {
        var resolver = new RecordingResolver();
        var invoker = CreateInvoker(resolver, new InMemoryTicketRegistry(), Target("a", "Zammad"));

        await invoker.SendCredentialRotationFailedEventAsync("Bot app", "object-1", "boom");
        await invoker.SendCredentialRotatedEventAsync("Bot app", "object-1", null);

        Assert.Single(resolver.Client.ClosedTickets);
    }

    // Automation failures — one ticket per target, closed when that target recovers.

    [Fact]
    public async Task SendAutomationFailedEventAsync_WhenConfigured_CreatesAHighUrgencyTicketNamingTheTarget()
    {
        var resolver = new RecordingResolver();
        var invoker = CreateInvoker(resolver, new InMemoryTicketRegistry(), Target("a", "Zammad"));

        await invoker.SendAutomationFailedEventAsync("desktop-com", "target-1", "arc.windows", "mint-rdgw001", "HCRP409");

        var ticket = Assert.Single(resolver.Client.CreatedTickets);
        Assert.Equal(ServiceDeskUrgency.High, ticket.Urgency);
        Assert.Contains("mint-rdgw001", ticket.Subject, StringComparison.Ordinal);
        Assert.Contains("HCRP409", ticket.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendAutomationFailedEventAsync_WhenTheTargetIsNotSubscribed_DoesNotCreateATicket()
    {
        var resolver = new RecordingResolver();
        var invoker = CreateInvoker(resolver, new InMemoryTicketRegistry(), Target("a", "Zammad", WebhookEvents.Failed));

        await invoker.SendAutomationFailedEventAsync("desktop-com", "target-1", "arc.windows", "mint-rdgw001", "boom");

        Assert.Empty(resolver.Client.CreatedTickets);
    }

    [Fact]
    public async Task SendAutomationFailedEventAsync_ForTheSameTargetAgain_OpensOneTicketOnly()
    {
        var resolver = new RecordingResolver();
        var invoker = CreateInvoker(resolver, new InMemoryTicketRegistry(), Target("a", "Zammad"));

        await invoker.SendAutomationFailedEventAsync("desktop-com", "target-1", "arc.windows", "mint-rdgw001", "boom");
        await invoker.SendAutomationFailedEventAsync("desktop-com", "target-1", "arc.windows", "mint-rdgw001", "boom again");

        Assert.Single(resolver.Client.CreatedTickets);
    }

    [Fact]
    public async Task SendAutomationFailedEventAsync_ForADifferentTarget_OpensItsOwnTicket()
    {
        var resolver = new RecordingResolver();
        var invoker = CreateInvoker(resolver, new InMemoryTicketRegistry(), Target("a", "Zammad"));

        await invoker.SendAutomationFailedEventAsync("desktop-com", "target-1", "arc.windows", "mint-rdgw001", "boom");
        await invoker.SendAutomationFailedEventAsync("desktop-com", "target-2", "arc.linux.nginx", "mcl-unifi001", "boom");

        Assert.Equal(2, resolver.Client.CreatedTickets.Count);
    }

    [Fact]
    public async Task SendAutomationRecoveredAsync_ClosesTheOpenTicketEvenWhenTheTargetIsNotSubscribed()
    {
        var resolver = new RecordingResolver();
        var registry = new InMemoryTicketRegistry();
        var subscribed = CreateInvoker(resolver, registry, Target("a", "Zammad"));

        await subscribed.SendAutomationFailedEventAsync("desktop-com", "target-1", "arc.windows", "mint-rdgw001", "boom");

        // Same registry, but the target now listens to something else: the open ticket must still clear.
        var unsubscribed = CreateInvoker(resolver, registry, Target("a", "Zammad", WebhookEvents.Failed));

        await unsubscribed.SendAutomationRecoveredAsync("desktop-com", "target-1", "mint-rdgw001");

        var closed = Assert.Single(resolver.Client.ClosedTickets);
        Assert.Contains("closed automatically", closed.Note, StringComparison.Ordinal);

        // The record is gone, so a later failure is reported again.
        await subscribed.SendAutomationFailedEventAsync("desktop-com", "target-1", "arc.windows", "mint-rdgw001", "boom");

        Assert.Equal(2, resolver.Client.CreatedTickets.Count);
    }

    [Fact]
    public async Task SendAutomationRecoveredAsync_WithNoOpenTicket_DoesNothing()
    {
        var resolver = new RecordingResolver();
        var invoker = CreateInvoker(resolver, new InMemoryTicketRegistry(), Target("a", "Zammad"));

        await invoker.SendAutomationRecoveredAsync("desktop-com", "target-1", "mint-rdgw001");

        Assert.Empty(resolver.Client.CreatedTickets);
        Assert.Empty(resolver.Client.ClosedTickets);
    }

    [Fact]
    public async Task SendUpdateAvailableEventAsync_ForTheSameRelease_OpensOneTicketOnly()
    {
        var resolver = new RecordingResolver();
        var invoker = CreateInvoker(resolver, new InMemoryTicketRegistry(), Target("a", "Zammad"));

        await invoker.SendUpdateAvailableEventAsync("1.0.0", "1.1.0");
        await invoker.SendUpdateAvailableEventAsync("1.0.0", "1.1.0");
        await invoker.SendUpdateAvailableEventAsync("1.0.0", "1.2.0");

        Assert.Equal(2, resolver.Client.CreatedTickets.Count);
    }

    [Fact]
    public async Task SendFailedEventAsync_WithNoTicketRegistryConfigured_OpensATicketEveryTime()
    {
        // The null registry is what a deployment with no storage account configured gets.
        var resolver = new RecordingResolver();
        var invoker = CreateInvoker(resolver, new NullTicketRegistry(), Target("a", "Zammad"));

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);
        await invoker.SendFailedEventAsync("example-com", ["example.com"]);

        Assert.Equal(2, resolver.Client.CreatedTickets.Count);
    }

    private static ServiceDeskTarget Target(string id, string providerKey, WebhookEvents events = WebhookEvents.All) => new()
    {
        Id = id,
        ProviderKey = providerKey,
        BaseUrl = new Uri("https://service-desk.example/"),
        Events = events
    };

    private static ServiceDeskInvoker CreateInvoker(IServiceDeskClientResolver resolver, IServiceDeskTicketRegistry registry, params ServiceDeskTarget[] targets) =>
        new(resolver, registry, Microsoft.Extensions.Options.Options.Create(new ServiceDeskOptions { Targets = targets }), NullLogger<ServiceDeskInvoker>.Instance);

    /// <summary>Builds an invoker on the legacy single-provider settings, exercising the fallback path.</summary>
    private static ServiceDeskInvoker CreateInvoker(IServiceDeskClientResolver resolver, string? provider, WebhookEvents events = WebhookEvents.All)
    {
        var options = new ServiceDeskOptions
        {
            Provider = provider,
            BaseUrl = provider is null ? null : new Uri("https://service-desk.example/"),
            Events = events
        };

        return new ServiceDeskInvoker(resolver, new InMemoryTicketRegistry(), Microsoft.Extensions.Options.Options.Create(options), NullLogger<ServiceDeskInvoker>.Instance);
    }

    private class RecordingResolver : IServiceDeskClientResolver
    {
        public RecordingServiceDeskClient Client { get; } = new();

        public List<string> ResolvedTargetIds { get; } = [];

        public bool CanClose { get => Client.CanCloseTickets; init => Client.CanCloseTickets = value; }

        public virtual IServiceDeskClient Resolve(ServiceDeskTarget target)
        {
            // Targets are notified concurrently (Task.WhenAll), so the recording has to be safe.
            lock (ResolvedTargetIds)
            {
                ResolvedTargetIds.Add(target.Id);
            }

            return Client;
        }
    }

    private sealed class PartiallyThrowingResolver(string throwingTargetId) : RecordingResolver
    {
        public override IServiceDeskClient Resolve(ServiceDeskTarget target)
        {
            var client = base.Resolve(target);

            return target.Id == throwingTargetId ? new ThrowingServiceDeskClient() : client;
        }
    }

    private sealed class ThrowingResolver : IServiceDeskClientResolver
    {
        public IServiceDeskClient Resolve(ServiceDeskTarget target) => new ThrowingServiceDeskClient();
    }

    private sealed class RecordingServiceDeskClient : IServiceDeskClient
    {
        private int _created;

        public List<ServiceDeskTicket> CreatedTickets { get; } = [];

        public List<(string TicketId, string Note)> ClosedTickets { get; } = [];

        public bool CanCloseTickets { get; set; } = true;

        public Task<string?> CreateTicketAsync(ServiceDeskTicket ticket, CancellationToken cancellationToken = default)
        {
            lock (CreatedTickets)
            {
                CreatedTickets.Add(ticket);

                return Task.FromResult<string?>($"ticket-{++_created}");
            }
        }

        public Task CloseTicketAsync(string ticketId, string note, CancellationToken cancellationToken = default)
        {
            lock (ClosedTickets)
            {
                ClosedTickets.Add((ticketId, note));
            }

            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingServiceDeskClient : IServiceDeskClient
    {
        public Task<string?> CreateTicketAsync(ServiceDeskTicket ticket, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("delivery failed");
    }

    private sealed class InMemoryTicketRegistry : IServiceDeskTicketRegistry
    {
        private readonly ConcurrentDictionary<string, ServiceDeskTicketRecord> _records = new(StringComparer.Ordinal);

        public Task<ServiceDeskTicketRecord?> GetAsync(string targetId, string correlationKey, CancellationToken cancellationToken = default) =>
            Task.FromResult(_records.GetValueOrDefault($"{targetId}|{correlationKey}"));

        public Task UpsertAsync(ServiceDeskTicketRecord record, CancellationToken cancellationToken = default)
        {
            _records[$"{record.TargetId}|{record.CorrelationKey}"] = record;

            return Task.CompletedTask;
        }

        public Task RemoveAsync(string targetId, string correlationKey, CancellationToken cancellationToken = default)
        {
            _records.TryRemove($"{targetId}|{correlationKey}", out _);

            return Task.CompletedTask;
        }
    }

    private sealed class NullTicketRegistry : IServiceDeskTicketRegistry
    {
        public Task<ServiceDeskTicketRecord?> GetAsync(string targetId, string correlationKey, CancellationToken cancellationToken = default) =>
            Task.FromResult<ServiceDeskTicketRecord?>(null);

        public Task UpsertAsync(ServiceDeskTicketRecord record, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task RemoveAsync(string targetId, string correlationKey, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
