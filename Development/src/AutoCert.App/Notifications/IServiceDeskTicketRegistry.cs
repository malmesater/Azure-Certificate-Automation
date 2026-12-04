namespace AutoCert.App.Notifications;

/// <summary>
/// One ticket this deployment has open for a recurring problem, remembered so the next occurrence
/// does not open a second one.
/// </summary>
/// <param name="TargetId">The service desk the ticket lives in — the same problem opens one ticket per configured target.</param>
/// <param name="CorrelationKey">What the ticket is about, e.g. <c>Failed|contoso-com</c>. Stable across occurrences.</param>
/// <param name="TicketId">The provider's own id for the ticket, when it returned one. Null means the ticket can be suppressed against but not closed.</param>
/// <param name="OpenedAtUtc">When the ticket was opened, so an operator can see how long a problem has been running.</param>
public sealed record ServiceDeskTicketRecord(string TargetId, string CorrelationKey, string? TicketId, DateTimeOffset OpenedAtUtc);

/// <summary>
/// Remembers which service desk tickets are currently open, so a certificate that fails every
/// night opens one ticket rather than one per night, and so the ticket can be closed again when
/// the problem clears.
/// </summary>
public interface IServiceDeskTicketRegistry
{
    Task<ServiceDeskTicketRecord?> GetAsync(string targetId, string correlationKey, CancellationToken cancellationToken = default);

    Task UpsertAsync(ServiceDeskTicketRecord record, CancellationToken cancellationToken = default);

    Task RemoveAsync(string targetId, string correlationKey, CancellationToken cancellationToken = default);
}

/// <summary>
/// Used when no storage account is configured for the registry. Every event then opens a ticket,
/// which is how the service desk channel behaved before ticket correlation existed — deliberately
/// degrading rather than failing, since notifications must never block the operation that
/// triggered them.
/// </summary>
internal sealed class NullServiceDeskTicketRegistry : IServiceDeskTicketRegistry
{
    public Task<ServiceDeskTicketRecord?> GetAsync(string targetId, string correlationKey, CancellationToken cancellationToken = default) =>
        Task.FromResult<ServiceDeskTicketRecord?>(null);

    public Task UpsertAsync(ServiceDeskTicketRecord record, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task RemoveAsync(string targetId, string correlationKey, CancellationToken cancellationToken = default) => Task.CompletedTask;
}
