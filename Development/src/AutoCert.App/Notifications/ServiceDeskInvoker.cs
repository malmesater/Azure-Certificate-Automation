using AutoCert.App.Options;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCert.App.Notifications;

// Mirrors WebhookInvoker: one Send*EventAsync method per event, each gated by its own
// WebhookEvents flag check (ServiceDeskOptions reuses WebhookEvents rather than a separate enum,
// since the set of notifiable events is shared across every channel), building a plain-text
// ServiceDeskTicket and fanning it out to every configured target whose own event mask matches.
// Delivery failures are logged and swallowed per target — a broken service desk integration should
// never fail the underlying certificate/credential/update operation that triggered it, nor stop
// the other targets from being told.
//
// Unlike the webhook channel, tickets are correlated: a problem that recurs every night must not
// open a ticket every night. Each event carries a correlation key, and failure events are
// suppressed while a ticket for the same key is still open. The matching success event clears the
// record and closes the ticket where the provider supports it.
public partial class ServiceDeskInvoker(
    IServiceDeskClientResolver clientResolver,
    IServiceDeskTicketRegistry ticketRegistry,
    IOptions<ServiceDeskOptions> options,
    ILogger<ServiceDeskInvoker> logger)
{
    private readonly ServiceDeskOptions _options = options.Value;

    public Task SendCompletedEventAsync(string certificateName, DateTimeOffset? expirationDate, IEnumerable<string> dnsNames, string acmeEndpoint)
    {
        var names = string.Join(", ", dnsNames);
        var expiration = expirationDate is not null ? $" New expiration: {expirationDate:u}." : string.Empty;

        return DispatchAsync(
            WebhookEvents.Completed,
            new ServiceDeskTicket(
                $"Certificate issued/renewed: {certificateName}",
                $"Certificate '{certificateName}' ({names}) was issued/renewed/distributed via {acmeEndpoint}.{expiration}",
                ServiceDeskUrgency.Low),
            resolvesKey: FailureKey(WebhookEvents.Failed, certificateName),
            resolutionNote: $"Certificate '{certificateName}' was issued/renewed successfully, so this ticket was closed automatically by AutoCert.");
    }

    public Task SendFailedEventAsync(string certificateName, IEnumerable<string> dnsNames)
    {
        var names = string.Join(", ", dnsNames);

        return DispatchAsync(
            WebhookEvents.Failed,
            new ServiceDeskTicket(
                $"Certificate issuance/renewal failed: {certificateName}",
                $"Certificate '{certificateName}' ({names}) failed to issue/renew/distribute. Check the AutoCert function app logs for details.",
                ServiceDeskUrgency.High),
            correlationKey: FailureKey(WebhookEvents.Failed, certificateName));
    }

    public Task SendUpdateAvailableEventAsync(string currentVersion, string latestVersion) =>
        DispatchAsync(
            WebhookEvents.UpdateAvailable,
            new ServiceDeskTicket(
                "AutoCert update available",
                $"A newer AutoCert release ({latestVersion}) is available. Running version: {currentVersion}.",
                ServiceDeskUrgency.Low),
            // Keyed on the release, not the day: one ticket per version published, rather than one
            // every time the update check runs until somebody upgrades.
            correlationKey: FailureKey(WebhookEvents.UpdateAvailable, latestVersion));

    public Task SendCredentialRotatedEventAsync(string displayName, string objectId, DateTimeOffset? newExpiresAtUtc)
    {
        var expiration = newExpiresAtUtc is not null ? $" Expires: {newExpiresAtUtc:u}." : string.Empty;

        return DispatchAsync(
            WebhookEvents.CredentialRotated,
            new ServiceDeskTicket(
                $"Entra ID credential rotated: {displayName}",
                $"A new credential was added for Entra object '{objectId}' ({displayName}).{expiration}",
                ServiceDeskUrgency.Low),
            resolvesKey: FailureKey(WebhookEvents.CredentialRotationFailed, objectId),
            resolutionNote: $"The credential for Entra object '{objectId}' ({displayName}) rotated successfully, so this ticket was closed automatically by AutoCert.");
    }

    public Task SendCredentialRotationFailedEventAsync(string displayName, string objectId, string error) =>
        DispatchAsync(
            WebhookEvents.CredentialRotationFailed,
            new ServiceDeskTicket(
                $"Entra ID credential rotation failed: {displayName}",
                $"Rotating the credential for Entra object '{objectId}' ({displayName}) failed: {error}",
                ServiceDeskUrgency.High),
            correlationKey: FailureKey(WebhookEvents.CredentialRotationFailed, objectId));

    public Task SendAutomationFailedEventAsync(string certificateName, string targetId, string targetType, string targetName, string error) =>
        DispatchAsync(
            WebhookEvents.AutomationFailed,
            new ServiceDeskTicket(
                $"Automation failed: {certificateName} on {targetName}",
                $"Updating certificate '{certificateName}' on {targetType} '{targetName}' failed: {error}",
                ServiceDeskUrgency.High),
            // Keyed on the automation target, not the certificate: a machine that keeps failing
            // opens one ticket however many renewals it misses, and another machine failing for
            // the same certificate gets its own.
            correlationKey: AutomationFailureKey(targetId));

    /// <summary>
    /// An automation target that previously failed is fine again (it succeeded, or had nothing left
    /// to do): closes its open ticket, if any. Opens nothing, so there is no event flag for it.
    /// </summary>
    public Task SendAutomationRecoveredAsync(string certificateName, string targetId, string targetName)
    {
        var targets = _options.EffectiveTargets;

        if (targets.Count == 0)
        {
            return Task.CompletedTask;
        }

        return Task.WhenAll(targets.Select(target => ResolveOpenTicketAsync(
            target,
            AutomationFailureKey(targetId),
            $"Certificate '{certificateName}' was updated on '{targetName}' successfully, so this ticket was closed automatically by AutoCert.")));
    }

    private static string AutomationFailureKey(string targetId) => FailureKey(WebhookEvents.AutomationFailed, targetId);

    /// <summary>What a recurring problem is keyed on: the event that reports it plus its subject.</summary>
    private static string FailureKey(WebhookEvents triggeredEvent, string subject) => $"{triggeredEvent}|{subject}";

    private Task DispatchAsync(
        WebhookEvents triggeredEvent,
        ServiceDeskTicket ticket,
        string? correlationKey = null,
        string? resolvesKey = null,
        string? resolutionNote = null)
    {
        var targets = _options.EffectiveTargets;

        if (targets.Count == 0)
        {
            return Task.CompletedTask;
        }

        // Resolution runs against every target, not only the ones subscribed to this event: a
        // target configured for failures alone still has to have its open ticket cleared when the
        // problem goes away, or it would suppress every future ticket for that certificate.
        return Task.WhenAll(targets.Select(target => DispatchToTargetAsync(target, triggeredEvent, ticket, correlationKey, resolvesKey, resolutionNote)));
    }

    private async Task DispatchToTargetAsync(
        ServiceDeskTarget target,
        WebhookEvents triggeredEvent,
        ServiceDeskTicket ticket,
        string? correlationKey,
        string? resolvesKey,
        string? resolutionNote)
    {
        if (resolvesKey is not null)
        {
            await ResolveOpenTicketAsync(target, resolvesKey, resolutionNote ?? string.Empty);
        }

        if ((target.Events & triggeredEvent) == 0)
        {
            return;
        }

        try
        {
            if (correlationKey is not null && await ticketRegistry.GetAsync(target.Id, correlationKey) is { } openTicket)
            {
                LogSuppressedDuplicate(logger, target.Id, correlationKey, openTicket.OpenedAtUtc);

                return;
            }

            var ticketId = await clientResolver.Resolve(target).CreateTicketAsync(ticket);

            if (correlationKey is not null)
            {
                await ticketRegistry.UpsertAsync(new ServiceDeskTicketRecord(target.Id, correlationKey, ticketId, DateTimeOffset.UtcNow));
            }
        }
        catch (Exception ex)
        {
            LogServiceDeskDeliveryException(logger, ex, target.Id);
        }
    }

    private async Task ResolveOpenTicketAsync(ServiceDeskTarget target, string resolvesKey, string resolutionNote)
    {
        try
        {
            if (await ticketRegistry.GetAsync(target.Id, resolvesKey) is not { } openTicket)
            {
                return;
            }

            var client = clientResolver.Resolve(target);

            if (openTicket.TicketId is { Length: > 0 } ticketId && client.CanCloseTickets)
            {
                await client.CloseTicketAsync(ticketId, resolutionNote);
            }

            // The record is dropped whether or not the remote ticket could be closed: its purpose
            // is to suppress duplicates, and the problem it described is over. A provider with no
            // close support just leaves the ticket for a human to finish.
            await ticketRegistry.RemoveAsync(target.Id, resolvesKey);
        }
        catch (Exception ex)
        {
            LogServiceDeskResolutionException(logger, ex, target.Id, resolvesKey);
        }
    }

    [LoggerMessage(LogLevel.Warning, "Service desk ticket creation threw an exception and was ignored. TargetId: {TargetId}")]
    private static partial void LogServiceDeskDeliveryException(ILogger logger, Exception exception, string targetId);

    [LoggerMessage(LogLevel.Warning, "Closing a resolved service desk ticket threw an exception and was ignored. TargetId: {TargetId}. CorrelationKey: {CorrelationKey}")]
    private static partial void LogServiceDeskResolutionException(ILogger logger, Exception exception, string targetId, string correlationKey);

    [LoggerMessage(LogLevel.Information, "Service desk ticket suppressed — one is already open for this problem. TargetId: {TargetId}. CorrelationKey: {CorrelationKey}. OpenedAt: {OpenedAtUtc}")]
    private static partial void LogSuppressedDuplicate(ILogger logger, string targetId, string correlationKey, DateTimeOffset openedAtUtc);
}
