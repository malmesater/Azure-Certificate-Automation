using AutoCert.App.Models;

namespace AutoCert.App.Settings;

// Field metadata for every service desk product the bot can open tickets in — the service desk
// equivalent of DnsProviderCatalog. A provider's Key is what a configured ServiceDeskTarget stores
// as its ProviderKey, and each field's Name is the last segment of the app setting a secret field
// is written to (AutoCert__ServiceDesk__<targetId>__<Name>), so a catalog entry maps 1:1 onto
// application settings the same way the DNS catalog does.
//
// Adding a provider here plus its IServiceDeskClient is the whole change: validation, the settings
// write side and the web UI all read this catalog rather than knowing about providers themselves.
//
// Field names are a shared vocabulary, not free-form: ServiceDeskAuthenticator reads Username,
// Password, ApiToken, ApiKey, ClientId, ClientSecret, TokenUrl, Scope, AuthHeaderName and
// AuthHeaderValue by those names to build the Authorization header. Anything else is the client's
// own.
public static class ServiceDeskProviderCatalog
{
    public static readonly IReadOnlyList<ServiceDeskProviderDescriptor> All =
    [
        new()
        {
            Key = "Jira",
            DisplayName = "Jira Service Management",
            AuthMode = ServiceDeskAuthMode.Basic,
            BaseUrlPlaceholder = "https://yourcompany.atlassian.net/",
            DocsUrl = "https://developer.atlassian.com/cloud/jira/service-desk/rest/api-group-request/",
            Fields =
            [
                Field("Username", "E-mail address", required: true, helpText: "The Atlassian account the request is raised as."),
                Field("ApiToken", "API token", required: true, isSecret: true, helpText: "An Atlassian API token. On Jira Data Center, use a personal access token instead."),
                Field("ServiceDeskId", "Service desk ID", required: true, helpText: "The numeric id of the JSM project, from its URL or GET /rest/servicedeskapi/servicedesk."),
                Field("RequestTypeId", "Request type ID", required: true, helpText: "The numeric id of the request type new tickets are raised as."),
                Field("ResolveTransitionId", "Resolve transition ID (optional)", helpText: "Workflow transition used to resolve an issue when the problem clears. Leave blank to leave issues open for a human.")
            ]
        },
        new()
        {
            Key = "Zendesk",
            DisplayName = "Zendesk",
            AuthMode = ServiceDeskAuthMode.EmailTokenAsBasic,
            BaseUrlPlaceholder = "https://yourcompany.zendesk.com/",
            DocsUrl = "https://developer.zendesk.com/api-reference/ticketing/tickets/tickets/",
            Fields =
            [
                Field("Username", "Agent e-mail address", required: true),
                Field("ApiToken", "API token", required: true, isSecret: true, helpText: "Enable token access under Admin Center → Apps and integrations → APIs.")
            ]
        },
        new()
        {
            Key = "Freshservice",
            DisplayName = "Freshservice",
            AuthMode = ServiceDeskAuthMode.ApiKeyAsBasicUser,
            BaseUrlPlaceholder = "https://yourcompany.freshservice.com/",
            DocsUrl = "https://api.freshservice.com/#create_a_ticket",
            Fields =
            [
                Field("ApiKey", "API key", required: true, isSecret: true, helpText: "From your Freshservice profile settings."),
                Field("RequesterEmail", "Requester e-mail", required: true, helpText: "The e-mail address tickets are raised on behalf of. Freshservice rejects a ticket without one.")
            ]
        },
        new()
        {
            Key = "Freshdesk",
            DisplayName = "Freshdesk",
            AuthMode = ServiceDeskAuthMode.ApiKeyAsBasicUser,
            BaseUrlPlaceholder = "https://yourcompany.freshdesk.com/",
            DocsUrl = "https://developers.freshdesk.com/api/#create_ticket",
            Fields =
            [
                Field("ApiKey", "API key", required: true, isSecret: true, helpText: "From your Freshdesk profile settings."),
                Field("RequesterEmail", "Requester e-mail", required: true, helpText: "The e-mail address tickets are raised on behalf of. Freshdesk rejects a ticket without one.")
            ]
        },
        new()
        {
            Key = "Topdesk",
            DisplayName = "TOPdesk",
            AuthMode = ServiceDeskAuthMode.Basic,
            BaseUrlPlaceholder = "https://yourcompany.topdesk.net/",
            DocsUrl = "https://developers.topdesk.com/explorer/?page=incident",
            Fields =
            [
                Field("Username", "Operator login name", required: true),
                Field("Password", "Application password", required: true, isSecret: true, helpText: "A TOPdesk application password, not the operator's own password."),
                Field("CallerId", "Caller ID", required: true, helpText: "UUID of the person incidents are registered for."),
                Field("OperatorGroupId", "Operator group ID (optional)", helpText: "UUID of the group incidents are assigned to."),
                Field("PriorityId", "Priority ID (optional)", helpText: "UUID of the priority applied to new incidents."),
                Field("ClosedStatusId", "Closed processing status ID (optional)", helpText: "UUID of the processing status used to close an incident when the problem clears. Leave blank to leave incidents open for a human.")
            ]
        },
        new()
        {
            Key = "ServiceNow",
            DisplayName = "ServiceNow",
            AuthMode = ServiceDeskAuthMode.Basic,
            BaseUrlPlaceholder = "https://yourinstance.service-now.com/",
            DocsUrl = "https://docs.servicenow.com/bundle/latest-release/page/integrate/inbound-rest/concept/c_TableAPI.html",
            Fields =
            [
                Field("Username", "Username", required: true, helpText: "The integration user the incident is created as."),
                Field("Password", "Password", required: true, isSecret: true)
            ]
        },
        new()
        {
            Key = "Zammad",
            DisplayName = "Zammad",
            AuthMode = ServiceDeskAuthMode.StaticToken,
            BaseUrlPlaceholder = "https://yourinstance.zammad.com/",
            DocsUrl = "https://docs.zammad.org/en/latest/api/ticket/index.html",
            // Either an API token or a username/password pair — see AnyOfRequiredFields below.
            AnyOfRequiredFields = ["ApiToken", "Password"],
            Fields =
            [
                Field("ApiToken", "API token", isSecret: true, helpText: "Recommended. Leave blank to authenticate with the username/password below instead."),
                Field("Username", "Username", helpText: "Only needed if not using an API token."),
                Field("Password", "Password", isSecret: true),
                Field("Group", "Group", defaultValue: "Users", helpText: "Zammad ticket group the ticket is filed in."),
                Field("RequesterEmail", "Requester e-mail", helpText: "The ticket's \"customer\" (reporter); created in Zammad if it does not exist yet. Falls back to the user the API token or username belongs to when blank.")
            ]
        },
        new()
        {
            Key = "GenericRest",
            DisplayName = "Generic REST (custom)",
            AuthMode = ServiceDeskAuthMode.CustomHeader,
            BaseUrlPlaceholder = "https://servicedesk.example.com/",
            Fields =
            [
                Field("TicketPath", "Ticket path", required: true, defaultValue: "api/tickets", helpText: "Path the ticket is POSTed to, relative to the base URL above."),
                Field(
                    "BodyTemplate",
                    "Body template",
                    required: true,
                    defaultValue: """{"title": "{{subject}}", "body": "{{description}}", "priority": "{{urgency}}"}""",
                    helpText: "JSON body for a new ticket. {{subject}}, {{description}} and {{urgency}} are substituted, escaped so they cannot break the JSON.",
                    isMultiline: true),
                Field("AuthHeaderValue", "Authorization header value", isSecret: true, helpText: "Sent verbatim, e.g. \"Bearer eyJ…\" or \"Basic dXNlcjpwYXNz\"."),
                Field("AuthHeaderName", "Authorization header name", defaultValue: "Authorization", helpText: "Change only if the system expects an API key in a header of its own."),
                Field("TicketIdProperty", "Ticket ID property (optional)", helpText: "Property in the response holding the new ticket's id. Needed only to close tickets automatically."),
                Field("ClosePath", "Close path (optional)", helpText: "Path a resolved ticket is PUT to. {{ticketId}} is substituted."),
                Field("CloseBodyTemplate", "Close body template (optional)", helpText: "JSON body sent when closing. {{ticketId}} and {{note}} are substituted.", isMultiline: true)
            ]
        }
    ];

    public static ServiceDeskProviderDescriptor? Find(string? key) =>
        All.FirstOrDefault(provider => string.Equals(provider.Key, key, StringComparison.OrdinalIgnoreCase));

    private static ProviderFieldDescriptor Field(string name, string label, bool required = false, bool isSecret = false, string? defaultValue = null, string? helpText = null, bool isMultiline = false) =>
        new()
        {
            Name = name,
            Label = label,
            Required = required,
            IsSecret = isSecret,
            DefaultValue = defaultValue,
            HelpText = helpText,
            IsMultiline = isMultiline
        };
}
