using System.Text;
using System.Text.Json;

using Azure.Core;

namespace AutoCert.App.Services.Entra;

public sealed partial class GraphEntraDirectoryService
{
    /// <summary>
    /// Resolves the bot's own Entra object id from the "oid" claim of a Graph access token — the
    /// same value Managed Identity tokens carry as their service principal's object id. Avoids an
    /// extra Graph round-trip (e.g. filtering service principals by client id) just to answer
    /// "is the bot an owner of this object?" for the read-only listing views.
    /// </summary>
    private async Task<string?> ResolveBotObjectIdAsync(CancellationToken cancellationToken)
    {
        if (_cachedBotObjectId is not null)
        {
            return _cachedBotObjectId;
        }

        _cachedBotObjectId = await ResolveObjectIdFromTokenAsync(_credential, cancellationToken).ConfigureAwait(false);
        return _cachedBotObjectId;
    }

    /// <summary>
    /// Sub-tenant counterpart to <see cref="ResolveBotObjectIdAsync"/> — resolves the configured
    /// sub-tenant app's own Entra object id (in ITS tenant) from its own access token, used as the
    /// "owner" identity for ownership checks on objects read from that tenant.
    /// </summary>
    private async Task<string?> ResolveSubTenantObjectIdAsync(CancellationToken cancellationToken)
    {
        if (_cachedSubTenantObjectId is not null)
        {
            return _cachedSubTenantObjectId;
        }

        if (_subTenantClient.Credential is not { } credential)
        {
            return null;
        }

        _cachedSubTenantObjectId = await ResolveObjectIdFromTokenAsync(credential, cancellationToken).ConfigureAwait(false);
        return _cachedSubTenantObjectId;
    }

    private async Task<string?> ResolveObjectIdFromTokenAsync(TokenCredential credential, CancellationToken cancellationToken)
    {
        try
        {
            var token = await credential.GetTokenAsync(new TokenRequestContext(["https://graph.microsoft.com/.default"]), cancellationToken).ConfigureAwait(false);
            var segments = token.Token.Split('.');

            if (segments.Length < 2)
            {
                return null;
            }

            var payload = segments[1];
            var padded = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=').Replace('-', '+').Replace('_', '/');
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(padded));

            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("oid", out var oid))
            {
                return oid.GetString();
            }
        }
        catch (Exception ex)
        {
            LogBotObjectIdResolutionFailed(_logger, ex);
        }

        return null;
    }
}
