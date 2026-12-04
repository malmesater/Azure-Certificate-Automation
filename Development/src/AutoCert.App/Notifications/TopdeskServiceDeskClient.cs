using System.Text.Json;

using AutoCert.App.Models;
using AutoCert.App.Options;

namespace AutoCert.App.Notifications;

// TOPdesk Incident API: https://developers.topdesk.com/explorer/?page=incident
//
// TOPdesk models almost everything as a reference to an existing record rather than a literal, so
// the caller (the person the incident is registered for) is a configured id and the closing status
// is a configured id too. Authentication is Basic with an application password, not a user password.
internal sealed class TopdeskServiceDeskClient(
    ServiceDeskProviderDescriptor descriptor,
    ServiceDeskTarget target,
    IHttpClientFactory httpClientFactory,
    IServiceDeskAuthenticator authenticator) : ServiceDeskClientBase(descriptor, target, httpClientFactory, authenticator)
{
    private const string IncidentsApi = "tas/api/incidents";

    protected override string TicketPath => IncidentsApi;

    protected override HttpContent CreateTicketContent(ServiceDeskTicket ticket) => Json(new
    {
        // briefDescription is the incident's one-line title and is capped at 80 characters — a
        // longer subject is rejected outright rather than truncated by TOPdesk.
        briefDescription = Truncate(ticket.Subject, 80),
        request = ticket.Description,
        caller = new { id = Field("CallerId") },
        operatorGroup = OptionalField("OperatorGroupId") is { } operatorGroupId ? new { id = operatorGroupId } : null,
        priority = OptionalField("PriorityId") is { } priorityId ? new { id = priorityId } : null,
        urgency = MapUrgency(ticket.Urgency)
    });

    protected override string? ReadTicketId(JsonElement response) => ReadId(response, "id");

    // Closing an incident means setting it to a processing status that counts as closed, and those
    // are per-installation records. Without one configured the incident is left open.
    public override bool CanCloseTickets => OptionalField("ClosedStatusId") is not null;

    protected override (HttpMethod Method, string Path, HttpContent Content)? BuildClose(string ticketId, string note)
    {
        if (OptionalField("ClosedStatusId") is not { } closedStatusId)
        {
            return null;
        }

        return (HttpMethod.Patch, $"{IncidentsApi}/id/{Uri.EscapeDataString(ticketId)}", Json(new
        {
            processingStatus = new { id = closedStatusId },
            action = note
        }));
    }

    /// <summary>
    /// TOPdesk has no numeric urgency literal — it uses named references — so the mapping is
    /// carried as the incident's own "urgency" name and left unset when it would be the default.
    /// </summary>
    private static object? MapUrgency(ServiceDeskUrgency urgency) =>
        urgency == ServiceDeskUrgency.High ? new { name = "High" } : null;

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
