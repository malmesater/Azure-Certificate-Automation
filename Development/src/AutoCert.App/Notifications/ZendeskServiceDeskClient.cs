using System.Text.Json;

using AutoCert.App.Models;
using AutoCert.App.Options;

namespace AutoCert.App.Notifications;

// Zendesk Tickets API: https://developer.zendesk.com/api-reference/ticketing/tickets/tickets/#create-ticket
internal sealed class ZendeskServiceDeskClient(
    ServiceDeskProviderDescriptor descriptor,
    ServiceDeskTarget target,
    IHttpClientFactory httpClientFactory,
    IServiceDeskAuthenticator authenticator) : ServiceDeskClientBase(descriptor, target, httpClientFactory, authenticator)
{
    protected override string TicketPath => "api/v2/tickets.json";

    protected override HttpContent CreateTicketContent(ServiceDeskTicket ticket) => Json(new
    {
        ticket = new
        {
            subject = ticket.Subject,
            // Internal note rather than a public reply: these tickets are raised by automation for
            // the operations team, and a public comment would e-mail the ticket's requester.
            comment = new { body = ticket.Description, @public = false },
            priority = MapPriority(ticket.Urgency),
            tags = new[] { "autocert" }
        }
    });

    protected override string? ReadTicketId(JsonElement response) =>
        response.TryGetProperty("ticket", out var created) ? ReadId(created, "id") : null;

    public override bool CanCloseTickets => true;

    // "solved" rather than "closed": Zendesk treats closed as permanently immutable, while solved
    // is the state an agent sets and can still be reopened from.
    protected override (HttpMethod Method, string Path, HttpContent Content)? BuildClose(string ticketId, string note) =>
        (HttpMethod.Put, $"api/v2/tickets/{Uri.EscapeDataString(ticketId)}.json", Json(new
        {
            ticket = new
            {
                status = "solved",
                comment = new { body = note, @public = false }
            }
        }));

    // Zendesk priorities: low, normal, high, urgent.
    private static string MapPriority(ServiceDeskUrgency urgency) => urgency switch
    {
        ServiceDeskUrgency.High => "high",
        ServiceDeskUrgency.Low => "low",
        _ => "normal"
    };
}
