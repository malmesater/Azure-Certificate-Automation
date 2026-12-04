using System.Text.Json;

using AutoCert.App.Models;
using AutoCert.App.Options;

namespace AutoCert.App.Notifications;

// Freshservice Tickets API: https://api.freshservice.com/#create_a_ticket
// Freshdesk Tickets API:   https://developers.freshdesk.com/api/#create_ticket
//
// One client for both Freshworks products: the request shape is the same (subject/description/
// email/priority/status at /api/v2/tickets), and the catalog carries them as two entries so each
// gets its own base URL and API key. The response differs — Freshservice wraps the created ticket
// in a "ticket" object, Freshdesk returns it bare — which ReadTicketId handles by trying both.
internal sealed class FreshworksServiceDeskClient(
    ServiceDeskProviderDescriptor descriptor,
    ServiceDeskTarget target,
    IHttpClientFactory httpClientFactory,
    IServiceDeskAuthenticator authenticator) : ServiceDeskClientBase(descriptor, target, httpClientFactory, authenticator)
{
    private const string TicketsApi = "api/v2/tickets";

    protected override string TicketPath => TicketsApi;

    protected override HttpContent CreateTicketContent(ServiceDeskTicket ticket) => Json(new
    {
        subject = ticket.Subject,
        description = ticket.Description,
        // Freshworks identifies the requester by e-mail and rejects a ticket without one.
        email = Field("RequesterEmail"),
        priority = MapPriority(ticket.Urgency),
        status = 2 // Open
    });

    protected override string? ReadTicketId(JsonElement response) =>
        (response.TryGetProperty("ticket", out var wrapped) ? ReadId(wrapped, "id") : null) ?? ReadId(response, "id");

    public override bool CanCloseTickets => true;

    // Freshworks ticket statuses: 2 = Open, 3 = Pending, 4 = Resolved, 5 = Closed.
    protected override (HttpMethod Method, string Path, HttpContent Content)? BuildClose(string ticketId, string note) =>
        (HttpMethod.Put, $"{TicketsApi}/{Uri.EscapeDataString(ticketId)}", Json(new
        {
            status = 4,
            description = note
        }));

    // Freshworks priorities: 1 = Low, 2 = Medium, 3 = High, 4 = Urgent.
    private static int MapPriority(ServiceDeskUrgency urgency) => urgency switch
    {
        ServiceDeskUrgency.High => 3,
        ServiceDeskUrgency.Low => 1,
        _ => 2
    };
}
