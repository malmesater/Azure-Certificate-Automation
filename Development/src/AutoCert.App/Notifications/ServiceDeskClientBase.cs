using System.Net.Http.Json;
using System.Text.Json;

using AutoCert.App.Models;
using AutoCert.App.Options;

namespace AutoCert.App.Notifications;

/// <summary>
/// The mechanics every service desk client shares: resolve the endpoint against the target's base
/// URL, authenticate, send the JSON body, and turn a non-success response into an exception naming
/// the provider. A concrete client supplies only the genuinely provider-specific pieces — the
/// ticket path, the request body, how to read an id out of the response, and (optionally) how to
/// close a ticket again.
/// </summary>
internal abstract class ServiceDeskClientBase(
    ServiceDeskProviderDescriptor descriptor,
    ServiceDeskTarget target,
    IHttpClientFactory httpClientFactory,
    IServiceDeskAuthenticator authenticator) : IServiceDeskClient
{
    /// <summary>Ticket-creation path, relative to the target's base URL.</summary>
    protected abstract string TicketPath { get; }

    /// <summary>The provider's request body for <paramref name="ticket"/>.</summary>
    protected abstract HttpContent CreateTicketContent(ServiceDeskTicket ticket);

    /// <summary>
    /// Runs before <see cref="CreateTicketContent"/>, for a provider that has to look something up
    /// on the remote side before it can build the ticket body.
    /// </summary>
    protected virtual Task PrepareTicketAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>The provider's own id for a ticket it just created, read out of its response.</summary>
    protected virtual string? ReadTicketId(JsonElement response) => null;

    /// <summary>
    /// Path and body for closing <paramref name="ticketId"/>, or null when this provider has no
    /// close implementation or the target has not configured what it needs to close one.
    /// </summary>
    protected virtual (HttpMethod Method, string Path, HttpContent Content)? BuildClose(string ticketId, string note) => null;

    /// <summary>
    /// Overridden by providers that implement <see cref="BuildClose"/>. Those needing an
    /// instance-specific status or transition id report false until the target configures it, so a
    /// half-configured target leaves its tickets open rather than failing the close.
    /// </summary>
    public virtual bool CanCloseTickets => false;

    /// <summary>A configured field value, credential or not — see <see cref="ServiceDeskTarget"/>.</summary>
    protected string? Field(string name) => target.Secrets.GetValueOrDefault(name) ?? target.Fields.GetValueOrDefault(name);

    /// <summary>A configured field value, or null when it is blank — for optional fields.</summary>
    protected string? OptionalField(string name) => Field(name) is { Length: > 0 } value ? value : null;

    protected static HttpContent Json(object body) => JsonContent.Create(body);

    public async Task<string?> CreateTicketAsync(ServiceDeskTicket ticket, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        await PrepareTicketAsync(cancellationToken);

        using var response = await SendAsync(HttpMethod.Post, TicketPath, CreateTicketContent(ticket), "ticket creation", cancellationToken);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);

            return ReadTicketId(document.RootElement);
        }
        catch (JsonException)
        {
            // A provider that answers with something other than JSON still created the ticket —
            // only the id for a later close is lost, which is not worth failing the delivery over.
            return null;
        }
    }

    public async Task CloseTicketAsync(string ticketId, string note, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ticketId);

        if (BuildClose(ticketId, note) is not { } close)
        {
            return;
        }

        using var response = await SendAsync(close.Method, close.Path, close.Content, "ticket close", cancellationToken);
    }

    /// <summary>An authenticated GET against the target, parsed as JSON — for lookups in <see cref="PrepareTicketAsync"/>.</summary>
    protected async Task<JsonElement> GetJsonAsync(string path, string operation, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, path, null, operation, cancellationToken);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        try
        {
            using var document = JsonDocument.Parse(body);

            return document.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new HttpRequestException($"{descriptor.DisplayName} {operation} returned a response that is not JSON.", ex);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content, string operation, CancellationToken cancellationToken)
    {
        var httpClient = httpClientFactory.CreateClient();

        using var request = new HttpRequestMessage(method, new Uri(target.BaseUrl, path)) { Content = content };

        await authenticator.ApplyAsync(request, descriptor, target, cancellationToken);

        var response = await httpClient.SendAsync(request, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var reason = await response.Content.ReadAsStringAsync(cancellationToken);

            response.Dispose();

            throw new HttpRequestException($"{descriptor.DisplayName} {operation} failed ({(int)response.StatusCode}): {reason}");
        }

        return response;
    }

    /// <summary>Reads a string or number property as a string — ticket ids come back as both.</summary>
    protected static string? ReadId(JsonElement element, string propertyName) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(propertyName, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number => value.ToString(),
                _ => null
            }
            : null;
}
