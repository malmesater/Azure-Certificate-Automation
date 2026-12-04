using System.Net.Http.Json;

using AutoCert.App.Models;
using AutoCert.App.Options;

using Microsoft.Extensions.Options;

namespace AutoCert.App.Notifications;

/// <summary>
/// Sends one real test message through a saved webhook target, service desk target or e-mail
/// recipient group and reports exactly what the other end answered. The channel invokers swallow
/// delivery errors on purpose (a broken channel must never fail a certificate renewal), which is
/// right for events and useless for checking a configuration — so this talks to the same clients
/// but lets the error through as text.
/// </summary>
/// <remarks>
/// Tests the configuration the app is <em>running with</em>: settings saved from the Settings page
/// only take effect after the app restarts, so a target that was only just saved reports "not found".
/// </remarks>
public sealed class NotificationTestService(
    IOptions<WebhookOptions> webhookOptions,
    IOptions<ServiceDeskOptions> serviceDeskOptions,
    IOptions<EmailOptions> emailOptions,
    IWebhookPayloadBuilderResolver payloadBuilderResolver,
    IHttpClientFactory httpClientFactory,
    IServiceDeskClientResolver serviceDeskClientResolver,
    IEmailSender emailSender)
{
    private const string TestNote = "This is a test from AutoCert's Settings page. Nothing needs to be done.";
    private const int MaxMessageLength = 400;

    public async Task<NotificationTestResult> TestAsync(NotificationTestRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        try
        {
            return request.Channel.ToLowerInvariant() switch
            {
                "webhook" => await TestWebhookAsync(request.Id, cancellationToken),
                "servicedesk" => await TestServiceDeskAsync(request.Id, cancellationToken),
                "email" => await TestEmailAsync(request.Id, cancellationToken),
                _ => new NotificationTestResult(false, $"Unknown channel '{request.Channel}'.")
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new NotificationTestResult(false, Describe(ex));
        }
    }

    private async Task<NotificationTestResult> TestWebhookAsync(string? id, CancellationToken cancellationToken)
    {
        var target = webhookOptions.Value.EffectiveTargets.FirstOrDefault(candidate => candidate.Id == id);

        if (target is null)
        {
            return NotRunning("webhook target");
        }

        var payload = payloadBuilderResolver.Resolve(target).BuildTest(TestNote);

        using var response = await httpClientFactory.CreateClient().PostAsJsonAsync(target.Endpoint, payload, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            // The endpoint URL is itself a secret for Slack/Teams, so it is never echoed back.
            return new NotificationTestResult(false, Truncate($"The endpoint answered HTTP {(int)response.StatusCode} {response.ReasonPhrase}. {body}"));
        }

        return new NotificationTestResult(true, $"Test message delivered (HTTP {(int)response.StatusCode}).");
    }

    private async Task<NotificationTestResult> TestServiceDeskAsync(string? id, CancellationToken cancellationToken)
    {
        var target = serviceDeskOptions.Value.EffectiveTargets.FirstOrDefault(candidate => candidate.Id == id);

        if (target is null)
        {
            return NotRunning("service desk");
        }

        var client = serviceDeskClientResolver.Resolve(target);
        var ticketId = await client.CreateTicketAsync(
            new ServiceDeskTicket("AutoCert test ticket", $"{TestNote} It can be closed.", ServiceDeskUrgency.Low),
            cancellationToken);

        var reference = ticketId is { Length: > 0 } ? $"Ticket {ticketId}" : "A ticket";

        if (ticketId is not { Length: > 0 } || !client.CanCloseTickets)
        {
            return new NotificationTestResult(true, $"{reference} was created. Close it by hand: this service desk cannot be closed from AutoCert.");
        }

        try
        {
            await client.CloseTicketAsync(ticketId, "Closed automatically: this was only a connection test.", cancellationToken);

            return new NotificationTestResult(true, $"{reference} was created and closed again.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new NotificationTestResult(true, $"{reference} was created, but closing it failed ({Describe(ex)}). Close it by hand.");
        }
    }

    private async Task<NotificationTestResult> TestEmailAsync(string? groupId, CancellationToken cancellationToken)
    {
        var options = emailOptions.Value;

        if (options.Provider == EmailProvider.None)
        {
            return new NotificationTestResult(false, "The e-mail channel is not enabled. Pick Graph or SMTP, save, and restart the app first.");
        }

        var recipients = options.EffectiveRecipientGroups
            .Where(group => string.IsNullOrWhiteSpace(groupId) || group.Id == groupId)
            .SelectMany(group => group.Recipients)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (recipients.Length == 0)
        {
            return NotRunning("recipient group");
        }

        await emailSender.SendAsync("AutoCert test e-mail", TestNote, recipients, cancellationToken);

        return new NotificationTestResult(true, $"Test e-mail sent to {recipients.Length} recipient(s). Check the inbox (and the spam folder).");
    }

    private static NotificationTestResult NotRunning(string what) =>
        new(false, $"That {what} is not part of the running configuration. Settings only take effect after the app restarts — restart it and try again.");

    internal static string Describe(Exception exception) => Truncate(exception.GetBaseException().Message);

    private static string Truncate(string text)
    {
        var singleLine = text.ReplaceLineEndings(" ").Trim();

        return singleLine.Length <= MaxMessageLength ? singleLine : string.Concat(singleLine.AsSpan(0, MaxMessageLength), "…");
    }
}
