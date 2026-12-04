using System.Text.Json;

using AutoCert.App.Models;
using AutoCert.App.Options;

namespace AutoCert.App.Notifications;

// Jira Service Management Service Desk API:
// https://developer.atlassian.com/cloud/jira/service-desk/rest/api-group-request/#api-rest-servicedeskapi-request-post
//
// A request is raised against a service desk and one of its request types, both of which are
// instance-specific numeric ids the operator reads off their own JSM project — hence both being
// required catalog fields rather than something this client can derive.
internal sealed class JiraServiceDeskClient(
    ServiceDeskProviderDescriptor descriptor,
    ServiceDeskTarget target,
    IHttpClientFactory httpClientFactory,
    IServiceDeskAuthenticator authenticator) : ServiceDeskClientBase(descriptor, target, httpClientFactory, authenticator)
{
    protected override string TicketPath => "rest/servicedeskapi/request";

    protected override HttpContent CreateTicketContent(ServiceDeskTicket ticket) => Json(new
    {
        serviceDeskId = Field("ServiceDeskId"),
        requestTypeId = Field("RequestTypeId"),
        requestFieldValues = new
        {
            summary = ticket.Subject,
            description = ticket.Description
        }
    });

    // issueKey ("SUP-1234") is the human-facing handle and is what the transition endpoint accepts,
    // so it is preferred over the numeric issueId.
    protected override string? ReadTicketId(JsonElement response) =>
        ReadId(response, "issueKey") ?? ReadId(response, "issueId");

    // Closing a Jira issue means executing a workflow transition, and transition ids are per
    // workflow — there is no id this client could assume. Without one configured, a resolved
    // certificate simply stops suppressing new tickets and the issue is left for a human.
    public override bool CanCloseTickets => OptionalField("ResolveTransitionId") is not null;

    protected override (HttpMethod Method, string Path, HttpContent Content)? BuildClose(string ticketId, string note)
    {
        if (OptionalField("ResolveTransitionId") is not { } transitionId)
        {
            return null;
        }

        return (HttpMethod.Post, $"rest/api/3/issue/{Uri.EscapeDataString(ticketId)}/transitions", Json(new
        {
            transition = new { id = transitionId },
            update = new
            {
                comment = new[]
                {
                    new { add = new { body = AtlassianDocument(note) } }
                }
            }
        }));
    }

    /// <summary>
    /// Jira Cloud's v3 REST API takes comment bodies as Atlassian Document Format rather than
    /// plain text, so a bare string is rejected.
    /// </summary>
    private static object AtlassianDocument(string text) => new
    {
        type = "doc",
        version = 1,
        content = new[]
        {
            new
            {
                type = "paragraph",
                content = new[] { new { type = "text", text } }
            }
        }
    };
}
