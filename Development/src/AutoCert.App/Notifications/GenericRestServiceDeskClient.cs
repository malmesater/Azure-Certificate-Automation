using System.Text;
using System.Text.Json;

using AutoCert.App.Models;
using AutoCert.App.Options;

namespace AutoCert.App.Notifications;

/// <summary>
/// The escape hatch: any service desk that accepts an authenticated JSON POST, configured rather
/// than coded. The operator supplies the path and a JSON body template with placeholders, so a
/// system with no native client here still gets tickets without waiting for one to be written.
/// </summary>
/// <remarks>
/// Substituted values are JSON-escaped, so a certificate name containing a quote or a description
/// spanning lines cannot break out of the template and corrupt the request.
/// </remarks>
internal sealed class GenericRestServiceDeskClient(
    ServiceDeskProviderDescriptor descriptor,
    ServiceDeskTarget target,
    IHttpClientFactory httpClientFactory,
    IServiceDeskAuthenticator authenticator) : ServiceDeskClientBase(descriptor, target, httpClientFactory, authenticator)
{
    protected override string TicketPath => Field("TicketPath") ?? string.Empty;

    protected override HttpContent CreateTicketContent(ServiceDeskTicket ticket) =>
        JsonBody(Render(Field("BodyTemplate") ?? "{}", new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["subject"] = ticket.Subject,
            ["description"] = ticket.Description,
            ["urgency"] = ticket.Urgency.ToString()
        }));

    /// <summary>
    /// The property the created ticket's id is read from, when the operator names one. Without it
    /// tickets are still created — they just cannot be closed again later.
    /// </summary>
    protected override string? ReadTicketId(JsonElement response) =>
        OptionalField("TicketIdProperty") is { } property ? ReadId(response, property) : null;

    public override bool CanCloseTickets => OptionalField("ClosePath") is not null && OptionalField("CloseBodyTemplate") is not null;

    protected override (HttpMethod Method, string Path, HttpContent Content)? BuildClose(string ticketId, string note)
    {
        if (OptionalField("ClosePath") is not { } closePath || OptionalField("CloseBodyTemplate") is not { } closeTemplate)
        {
            return null;
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ticketId"] = ticketId,
            ["note"] = note
        };

        // The id goes into a URL here rather than a JSON string, so it needs URL escaping instead.
        var path = closePath.Replace("{{ticketId}}", Uri.EscapeDataString(ticketId), StringComparison.Ordinal);

        return (HttpMethod.Put, path, JsonBody(Render(closeTemplate, values)));
    }

    private static HttpContent JsonBody(string json) => new StringContent(json, Encoding.UTF8, "application/json");

    /// <summary>Replaces each <c>{{name}}</c> placeholder with its JSON-escaped value.</summary>
    private static string Render(string template, IReadOnlyDictionary<string, string> values)
    {
        var rendered = new StringBuilder(template);

        foreach (var (name, value) in values)
        {
            rendered.Replace($"{{{{{name}}}}}", JsonEscape(value));
        }

        return rendered.ToString();
    }

    /// <summary>
    /// The value as it would appear inside a JSON string literal, without the surrounding quotes —
    /// the template supplies those.
    /// </summary>
    private static string JsonEscape(string value)
    {
        var encoded = JsonSerializer.Serialize(value);

        return encoded[1..^1];
    }
}
