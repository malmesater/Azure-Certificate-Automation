namespace AutoCert.App.Notifications;

public interface IServiceDeskClient
{
    /// <summary>
    /// Opens a ticket and returns the provider's own id for it, or null when the provider's
    /// response did not carry one. The id is what lets a later matching success event close the
    /// ticket again — see <see cref="CloseTicketAsync"/>.
    /// </summary>
    Task<string?> CreateTicketAsync(ServiceDeskTicket ticket, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether this client can close a ticket it opened. False for providers with no close
    /// implementation, and for those that need an instance-specific status/transition id that the
    /// target has not configured — in which case the ticket is simply left open.
    /// </summary>
    bool CanCloseTickets => false;

    /// <summary>Closes <paramref name="ticketId"/>, adding <paramref name="note"/> as the closing comment.</summary>
    Task CloseTicketAsync(string ticketId, string note, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed record ServiceDeskTicket(string Subject, string Description, ServiceDeskUrgency Urgency);

public enum ServiceDeskUrgency
{
    Low,
    Normal,
    High
}
