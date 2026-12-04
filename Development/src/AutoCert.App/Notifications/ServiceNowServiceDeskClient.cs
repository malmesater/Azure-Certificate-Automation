using System.Text.Json;

using AutoCert.App.Models;
using AutoCert.App.Options;

namespace AutoCert.App.Notifications;

// ServiceNow Table API: https://docs.servicenow.com/bundle/latest-release/page/integrate/inbound-rest/concept/c_TableAPI.html
internal sealed class ServiceNowServiceDeskClient(
    ServiceDeskProviderDescriptor descriptor,
    ServiceDeskTarget target,
    IHttpClientFactory httpClientFactory,
    IServiceDeskAuthenticator authenticator) : ServiceDeskClientBase(descriptor, target, httpClientFactory, authenticator)
{
    private const string IncidentTable = "api/now/table/incident";

    protected override string TicketPath => IncidentTable;

    protected override HttpContent CreateTicketContent(ServiceDeskTicket ticket) => Json(new
    {
        short_description = ticket.Subject,
        description = ticket.Description,
        urgency = MapUrgency(ticket.Urgency),
        impact = MapUrgency(ticket.Urgency)
    });

    // The Table API wraps the created record in a "result" object.
    protected override string? ReadTicketId(JsonElement response) =>
        response.TryGetProperty("result", out var result) ? ReadId(result, "sys_id") : null;

    public override bool CanCloseTickets => true;

    // Incident state 6 = Resolved, 7 = Closed. Resolved is the safer of the two: it is the state a
    // human would set, and it leaves the record reopenable.
    protected override (HttpMethod Method, string Path, HttpContent Content)? BuildClose(string ticketId, string note) =>
        (HttpMethod.Patch, $"{IncidentTable}/{Uri.EscapeDataString(ticketId)}", Json(new
        {
            state = "6",
            close_code = "Solved (Permanently)",
            close_notes = note,
            work_notes = note
        }));

    // ServiceNow urgency/impact scale: "1" = High, "2" = Medium, "3" = Low.
    private static string MapUrgency(ServiceDeskUrgency urgency) => urgency switch
    {
        ServiceDeskUrgency.High => "1",
        ServiceDeskUrgency.Low => "3",
        _ => "2"
    };
}
