using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;

using AutoCert.App.Models;
using AutoCert.App.Options;

namespace AutoCert.App.Notifications;

/// <summary>
/// The one place service desk credentials are turned into an <c>Authorization</c> header. Field
/// names below are the convention every catalog entry follows — a provider declares the fields it
/// needs and an auth mode, and gets its authentication for free.
/// </summary>
internal sealed class ServiceDeskAuthenticator(IHttpClientFactory httpClientFactory) : IServiceDeskAuthenticator, IDisposable
{
    internal const string UsernameField = "Username";
    internal const string PasswordField = "Password";
    internal const string ApiTokenField = "ApiToken";
    internal const string ApiKeyField = "ApiKey";
    internal const string ClientIdField = "ClientId";
    internal const string ClientSecretField = "ClientSecret";
    internal const string TokenUrlField = "TokenUrl";
    internal const string ScopeField = "Scope";
    internal const string AuthHeaderNameField = "AuthHeaderName";
    internal const string AuthHeaderValueField = "AuthHeaderValue";

    /// <summary>Refresh a token this long before it actually expires, so an in-flight request can't race the expiry.</summary>
    private static readonly TimeSpan ExpirySkew = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<string, CachedAccessToken> _tokenCache = new(StringComparer.Ordinal);

    // A single gate rather than one per target: token refreshes are rare (an access token lasts
    // minutes to hours) and a deployment has a handful of targets at most, so the contention this
    // can cause is far cheaper than the bookkeeping of a per-target lock.
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    public async ValueTask ApplyAsync(
        HttpRequestMessage request,
        ServiceDeskProviderDescriptor descriptor,
        ServiceDeskTarget target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(target);

        switch (descriptor.AuthMode)
        {
            case ServiceDeskAuthMode.Basic:
                // Password or API token in the password position — Jira Cloud's "e-mail : API
                // token" is plain Basic auth that just happens to call its secret a token.
                ApplyBasic(request, Value(target, UsernameField), Value(target, PasswordField) ?? Value(target, ApiTokenField));

                break;

            case ServiceDeskAuthMode.StaticToken:
                // Zammad's "HTTP Token Authentication", which it accepts instead of — not as well
                // as — Basic auth. Falling back to username/password when no token is configured is
                // the behaviour the single-provider Zammad client already had.
                if (Value(target, ApiTokenField) is { Length: > 0 } staticToken)
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Token", $"token={staticToken}");
                }
                else
                {
                    ApplyBasic(request, Value(target, UsernameField), Value(target, PasswordField));
                }

                break;

            case ServiceDeskAuthMode.ApiKeyAsBasicUser:
                // Freshservice/Freshdesk: the API key goes in the username position and the
                // password is an ignored placeholder.
                ApplyBasic(request, Value(target, ApiKeyField), "X");

                break;

            case ServiceDeskAuthMode.EmailTokenAsBasic:
                // Zendesk: Basic auth as "{email}/token" : "{apiToken}" — the literal "/token"
                // suffix is what tells Zendesk the secret is an API token rather than a password.
                ApplyBasic(request, $"{Value(target, UsernameField)}/token", Value(target, ApiTokenField));

                break;

            case ServiceDeskAuthMode.Bearer:
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Value(target, ApiTokenField));

                break;

            case ServiceDeskAuthMode.OAuth2ClientCredentials:
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetAccessTokenAsync(target, cancellationToken));

                break;

            case ServiceDeskAuthMode.CustomHeader:
                if (Value(target, AuthHeaderValueField) is { Length: > 0 } headerValue)
                {
                    // TryAddWithoutValidation so an unusual but legitimate scheme (or a
                    // non-Authorization header entirely) is not rejected by HttpClient's parser.
                    request.Headers.TryAddWithoutValidation(Value(target, AuthHeaderNameField) ?? "Authorization", headerValue);
                }

                break;

            default:
                throw new InvalidOperationException($"Service desk provider '{descriptor.Key}' declares an unsupported authentication mode '{descriptor.AuthMode}'.");
        }
    }

    public void Dispose() => _refreshGate.Dispose();

    /// <summary>
    /// A target's field value, secret or not. Credentials and plain fields are stored separately
    /// (secrets get their own app setting) but are one namespace from a provider's point of view.
    /// </summary>
    private static string? Value(ServiceDeskTarget target, string name) =>
        target.Secrets.GetValueOrDefault(name) ?? target.Fields.GetValueOrDefault(name);

    private static void ApplyBasic(HttpRequestMessage request, string? username, string? password)
    {
        if (string.IsNullOrEmpty(username))
        {
            return;
        }

        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}")));
    }

    private async Task<string> GetAccessTokenAsync(ServiceDeskTarget target, CancellationToken cancellationToken)
    {
        if (_tokenCache.TryGetValue(target.Id, out var cached) && !cached.IsExpired)
        {
            return cached.AccessToken;
        }

        await _refreshGate.WaitAsync(cancellationToken);

        try
        {
            // Re-check inside the gate: several events firing at once would otherwise each fetch
            // their own token for the same target.
            if (_tokenCache.TryGetValue(target.Id, out cached) && !cached.IsExpired)
            {
                return cached.AccessToken;
            }

            var token = await FetchAccessTokenAsync(target, cancellationToken);

            _tokenCache[target.Id] = token;

            return token.AccessToken;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task<CachedAccessToken> FetchAccessTokenAsync(ServiceDeskTarget target, CancellationToken cancellationToken)
    {
        var clientId = Value(target, ClientIdField);
        var clientSecret = Value(target, ClientSecretField);

        if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(clientSecret))
        {
            throw new InvalidOperationException($"Service desk target '{target.Id}' uses OAuth2 client credentials but has no {ClientIdField}/{ClientSecretField} configured.");
        }

        var tokenUrl = Value(target, TokenUrlField);

        if (string.IsNullOrEmpty(tokenUrl) || !Uri.TryCreate(target.BaseUrl, tokenUrl, out var tokenUri))
        {
            throw new InvalidOperationException($"Service desk target '{target.Id}' uses OAuth2 client credentials but has no usable {TokenUrlField} configured.");
        }

        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret
        };

        if (Value(target, ScopeField) is { Length: > 0 } scope)
        {
            form["scope"] = scope;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, tokenUri) { Content = new FormUrlEncodedContent(form) };
        using var response = await httpClientFactory.CreateClient().SendAsync(request, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var reason = await response.Content.ReadAsStringAsync(cancellationToken);

            throw new HttpRequestException($"OAuth2 token request for service desk target '{target.Id}' failed ({(int)response.StatusCode}): {reason}");
        }

        var payload = await response.Content.ReadFromJsonAsync<AccessTokenResponse>(cancellationToken)
            ?? throw new HttpRequestException($"OAuth2 token request for service desk target '{target.Id}' returned no payload.");

        if (string.IsNullOrEmpty(payload.AccessToken))
        {
            throw new HttpRequestException($"OAuth2 token request for service desk target '{target.Id}' returned no access token.");
        }

        // Treat a missing expires_in as a short-lived token rather than a permanent one: refetching
        // needlessly is cheap, serving an expired token is not.
        var lifetime = payload.ExpiresInSeconds > 0 ? TimeSpan.FromSeconds(payload.ExpiresInSeconds) : TimeSpan.FromMinutes(5);

        return new CachedAccessToken(payload.AccessToken, DateTimeOffset.UtcNow + lifetime);
    }

    private sealed record CachedAccessToken(string AccessToken, DateTimeOffset ExpiresAtUtc)
    {
        public bool IsExpired => DateTimeOffset.UtcNow >= ExpiresAtUtc - ExpirySkew;
    }

    private sealed class AccessTokenResponse
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; set; }

        [JsonPropertyName("expires_in")]
        public int ExpiresInSeconds { get; set; }
    }
}
