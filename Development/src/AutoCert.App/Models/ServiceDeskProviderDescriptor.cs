using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

/// <summary>
/// One service desk product the bot can open tickets in. Mirrors <see cref="DnsProviderDescriptor"/>:
/// the catalog (<c>AutoCert.App.Settings.ServiceDeskProviderCatalog</c>) is the single source of
/// truth for what a provider needs configured, so the web UI, the settings validation and the app
/// setting writes all follow from the descriptor rather than from per-provider code.
/// </summary>
public class ServiceDeskProviderDescriptor
{
    /// <summary>
    /// Stable key, stored as a target's <c>providerKey</c>. The two providers that predate the
    /// catalog keep their original <c>AutoCert__ServiceDesk__Provider</c> values ("ServiceNow",
    /// "Zammad") as their keys, so legacy configuration stays valid verbatim.
    /// </summary>
    [JsonPropertyName("key")]
    public required string Key { get; set; }

    [JsonPropertyName("displayName")]
    public required string DisplayName { get; set; }

    /// <summary>How the fields below turn into an <c>Authorization</c> header — see <see cref="ServiceDeskAuthMode"/>.</summary>
    [JsonPropertyName("authMode")]
    public required ServiceDeskAuthMode AuthMode { get; set; }

    [JsonPropertyName("fields")]
    public required IReadOnlyList<ProviderFieldDescriptor> Fields { get; set; }

    /// <summary>
    /// Names of fields of which at least one must have a value, for providers that accept more
    /// than one credential shape. Zammad takes either an API token or a username/password pair, so
    /// neither can be marked <see cref="ProviderFieldDescriptor.Required"/> on its own. Declared
    /// here rather than special-cased in the validation code, so a new provider with the same
    /// either/or shape needs no new branch.
    /// </summary>
    [JsonPropertyName("anyOfRequiredFields")]
    public IReadOnlyList<string> AnyOfRequiredFields { get; set; } = [];

    /// <summary>Example instance URL, shown as the base URL input's placeholder.</summary>
    [JsonPropertyName("baseUrlPlaceholder")]
    public string? BaseUrlPlaceholder { get; set; }

    /// <summary>Link to the vendor's API documentation, shown next to the provider in the UI.</summary>
    [JsonPropertyName("docsUrl")]
    public string? DocsUrl { get; set; }
}

/// <summary>
/// How a service desk target's configured fields are turned into an <c>Authorization</c> header.
/// Declared per provider in the catalog rather than per client, so the credential handling lives
/// in one place instead of being re-implemented in every <c>IServiceDeskClient</c>.
/// </summary>
/// <remarks>
/// Only the two modes the shipped clients already implement are consumed today; the rest are
/// declared here because the catalog entries and the field sets they imply are what the settings
/// UI needs, and they are wired up in Phase 44 Part C alongside the OAuth2 token cache.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<ServiceDeskAuthMode>))]
public enum ServiceDeskAuthMode
{
    /// <summary>HTTP Basic, <c>Username</c> : <c>Password</c> (or <c>ApiToken</c>). ServiceNow, TOPdesk, Jira Cloud.</summary>
    Basic,

    /// <summary>A provider-specific static token header. Zammad's <c>Authorization: Token token=…</c>.</summary>
    StaticToken,

    /// <summary>HTTP Basic with the API key as the username and a fixed dummy password. Freshservice, Freshdesk.</summary>
    ApiKeyAsBasicUser,

    /// <summary>HTTP Basic as <c>{Username}/token</c> : <c>{ApiToken}</c>. Zendesk.</summary>
    EmailTokenAsBasic,

    /// <summary><c>Authorization: Bearer {token}</c>. 4me, Jira Data Center personal access tokens.</summary>
    Bearer,

    /// <summary>OAuth2 client credentials with a cached access token. Halo, BMC Helix, ConnectWise, ServiceNow OAuth mode.</summary>
    OAuth2ClientCredentials,

    /// <summary>
    /// A header the operator supplies verbatim — <c>AuthHeaderName</c> (default
    /// <c>Authorization</c>) and <c>AuthHeaderValue</c>. Used by the Generic REST provider, where
    /// the scheme cannot be known in advance; covers bearer tokens, API-key headers and
    /// pre-encoded Basic alike.
    /// </summary>
    CustomHeader
}
