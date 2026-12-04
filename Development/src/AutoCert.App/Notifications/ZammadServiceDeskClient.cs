using System.Text.Json;

using AutoCert.App.Models;
using AutoCert.App.Options;

namespace AutoCert.App.Notifications;

// Zammad Tickets API: https://docs.zammad.org/en/latest/api/ticket/index.html
internal sealed class ZammadServiceDeskClient(
    ServiceDeskProviderDescriptor descriptor,
    ServiceDeskTarget target,
    IHttpClientFactory httpClientFactory,
    IServiceDeskAuthenticator authenticator) : ServiceDeskClientBase(descriptor, target, httpClientFactory, authenticator)
{
    private const string TicketsApi = "api/v1/tickets";
    private const string CurrentUserApi = "api/v1/users/me";

    private string? _customerId;

    protected override string TicketPath => TicketsApi;

    // Zammad will not create a ticket without a customer, and an agent's token does not default it
    // to the agent the way a customer's own login does. With no requester e-mail configured the
    // ticket is filed on the authenticating user — but an API token carries no username to name
    // them by, so their id is looked up instead.
    protected override async Task PrepareTicketAsync(CancellationToken cancellationToken)
    {
        if (OptionalField("RequesterEmail") is { } requesterEmail)
        {
            // "guess:" looks the user up by e-mail and creates them if they do not exist yet,
            // where a plain "customer": "<email>" fails the whole ticket on an unknown address.
            _customerId = $"guess:{requesterEmail}";

            return;
        }

        var currentUser = await GetJsonAsync(CurrentUserApi, "current user lookup", cancellationToken);

        _customerId = ReadId(currentUser, "id")
            ?? throw new HttpRequestException("Zammad current user lookup returned no user id.");
    }

    protected override HttpContent CreateTicketContent(ServiceDeskTicket ticket) => Json(new
    {
        title = ticket.Subject,
        group = OptionalField("Group") ?? "Users",
        customer_id = _customerId,
        priority_id = MapPriorityId(ticket.Urgency),
        article = new
        {
            subject = ticket.Subject,
            body = ticket.Description,
            type = "note",
            @internal = false
        }
    });

    protected override string? ReadTicketId(JsonElement response) => ReadId(response, "id");

    public override bool CanCloseTickets => true;

    // Zammad's default seeded states: 4 = closed. The closing note rides along as an article, the
    // same way the ticket body did.
    protected override (HttpMethod Method, string Path, HttpContent Content)? BuildClose(string ticketId, string note) =>
        (HttpMethod.Put, $"{TicketsApi}/{Uri.EscapeDataString(ticketId)}", Json(new
        {
            state_id = 4,
            article = new
            {
                body = note,
                type = "note",
                @internal = false
            }
        }));

    // Zammad's default seeded priorities: 1 = low, 2 = normal, 3 = high.
    private static int MapPriorityId(ServiceDeskUrgency urgency) => urgency switch
    {
        ServiceDeskUrgency.High => 3,
        ServiceDeskUrgency.Low => 1,
        _ => 2
    };
}
