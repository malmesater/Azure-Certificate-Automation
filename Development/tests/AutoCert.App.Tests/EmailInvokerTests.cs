using AutoCert.App.Notifications;
using AutoCert.App.Options;

using Microsoft.Extensions.Logging.Abstractions;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class EmailInvokerTests
{
    [Fact]
    public async Task SendCompletedEventAsync_WhenProviderNone_DoesNotSendEmail()
    {
        var sender = new RecordingEmailSender();
        var invoker = CreateInvoker(sender, EmailProvider.None);

        await invoker.SendCompletedEventAsync("example-com", DateTimeOffset.Parse("2026-07-01T00:00:00Z"), ["example.com"], "acme.example");

        Assert.Empty(sender.SentMessages);
    }

    [Fact]
    public async Task SendCompletedEventAsync_WhenCompletedEventDisabled_DoesNotSendEmail()
    {
        var sender = new RecordingEmailSender();
        var invoker = CreateInvoker(sender, EmailProvider.Smtp, WebhookEvents.Failed);

        await invoker.SendCompletedEventAsync("example-com", DateTimeOffset.Parse("2026-07-01T00:00:00Z"), ["example.com"], "acme.example");

        Assert.Empty(sender.SentMessages);
    }

    [Fact]
    public async Task SendCompletedEventAsync_WhenConfigured_SendsEmail()
    {
        var sender = new RecordingEmailSender();
        var invoker = CreateInvoker(sender, EmailProvider.Graph);

        await invoker.SendCompletedEventAsync("example-com", DateTimeOffset.Parse("2026-07-01T00:00:00Z"), ["example.com"], "acme.example");

        var message = Assert.Single(sender.SentMessages);
        Assert.Contains("example-com", message.Subject);
    }

    [Fact]
    public async Task SendFailedEventAsync_WhenConfigured_SendsEmail()
    {
        var sender = new RecordingEmailSender();
        var invoker = CreateInvoker(sender, EmailProvider.Smtp);

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);

        var message = Assert.Single(sender.SentMessages);
        Assert.Contains("failed", message.Subject);
    }

    [Fact]
    public async Task SendFailedEventAsync_WhenSenderThrows_DoesNotThrow()
    {
        var sender = new ThrowingEmailSender();
        var invoker = CreateInvoker(sender, EmailProvider.Smtp);

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);
    }

    [Fact]
    public async Task SendFailedEventAsync_WithMultipleOverlappingGroups_SendsOneEmailWithMergedDistinctRecipients()
    {
        var sender = new RecordingEmailSender();
        var options = new EmailOptions
        {
            Provider = EmailProvider.Smtp,
            SmtpHost = "smtp.example.com",
            RecipientGroups =
            [
                new EmailRecipientGroup { Id = "ops", Recipients = ["ops@example.com", "shared@example.com"], Events = WebhookEvents.Failed },
                new EmailRecipientGroup { Id = "leads", Recipients = ["shared@example.com", "lead@example.com"], Events = WebhookEvents.Failed | WebhookEvents.Completed },
                new EmailRecipientGroup { Id = "successes-only", Recipients = ["success@example.com"], Events = WebhookEvents.Completed },
            ]
        };
        var invoker = new EmailInvoker(sender, Microsoft.Extensions.Options.Options.Create(options), NullLogger<EmailInvoker>.Instance);

        await invoker.SendFailedEventAsync("example-com", ["example.com"]);

        var message = Assert.Single(sender.SentMessages);
        Assert.Equal(
            new[] { "ops@example.com", "shared@example.com", "lead@example.com" },
            message.Recipients);
    }

    private static EmailInvoker CreateInvoker(IEmailSender sender, EmailProvider provider, WebhookEvents events = WebhookEvents.All)
    {
        var options = new EmailOptions
        {
            Provider = provider,
            AutomationOwnerEmail = provider == EmailProvider.None ? null : "owner@example.com",
            GraphSenderUserPrincipalName = provider == EmailProvider.Graph ? "autocert@example.com" : null,
            SmtpHost = provider == EmailProvider.Smtp ? "smtp.example.com" : null,
            Events = events
        };

        return new EmailInvoker(sender, Microsoft.Extensions.Options.Options.Create(options), NullLogger<EmailInvoker>.Instance);
    }

    private sealed class RecordingEmailSender : IEmailSender
    {
        public List<(string Subject, string Body, IReadOnlyList<string> Recipients)> SentMessages { get; } = [];

        public Task SendAsync(string subject, string body, IReadOnlyList<string> recipients, CancellationToken cancellationToken = default)
        {
            SentMessages.Add((subject, body, recipients));

            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingEmailSender : IEmailSender
    {
        public Task SendAsync(string subject, string body, IReadOnlyList<string> recipients, CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException("delivery failed");
        }
    }
}
