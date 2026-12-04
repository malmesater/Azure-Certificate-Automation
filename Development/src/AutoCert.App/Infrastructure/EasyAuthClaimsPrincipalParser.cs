using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoCert.App.Infrastructure;

// Decodes App Service Authentication's ("Easy Auth") X-MS-CLIENT-PRINCIPAL request header into a
// ClaimsPrincipal. Needed because, unlike the in-process Functions worker model, the isolated
// worker does not populate HttpContext.User from Easy Auth automatically — see
// EasyAuthClaimsPrincipalMiddleware, which calls this, and docs/enterprise/README.md's
// authentication section for why.
//
// Header shape (documented at
// https://learn.microsoft.com/azure/app-service/configure-authentication-user-identities):
// base64 of a UTF-8 JSON object with a flat "claims" array, one {typ, val} pair per claim exactly
// as Microsoft Entra ID's token carried them — including one claim per app role, whose "typ" is
// the value of "role_typ" ("roles" for Entra ID app roles, which is what
// Services/AppRoleService.cs's IsInAppRole checks for verbatim).
public static class EasyAuthClaimsPrincipalParser
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    // Never throws: a missing, empty, or malformed header is treated the same as "no principal"
    // rather than failing the request, so a single garbled header can't turn into a 500 for
    // every function invocation. Callers that need to reject unauthenticated requests already do
    // so explicitly (see AddCertificate.cs and friends checking User.Identity?.IsAuthenticated).
    public static ClaimsPrincipal? Parse(string? headerValue)
    {
        if (string.IsNullOrWhiteSpace(headerValue))
        {
            return null;
        }

        ClientPrincipalData? data;

        try
        {
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(headerValue));
            data = JsonSerializer.Deserialize<ClientPrincipalData>(json, SerializerOptions);
        }
        catch (FormatException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }

        if (data?.Claims is not { Count: > 0 })
        {
            return null;
        }

        var claims = data.Claims
                          .Where(claim => !string.IsNullOrEmpty(claim.Typ) && claim.Val is not null)
                          .Select(claim => new Claim(claim.Typ!, claim.Val!));

        // A non-empty authenticationType is what makes ClaimsIdentity.IsAuthenticated (and
        // therefore ClaimsPrincipal.Identity.IsAuthenticated) return true — matching every HTTP
        // function's own User.Identity?.IsAuthenticated check.
        var identity = new ClaimsIdentity(
            claims,
            authenticationType: string.IsNullOrEmpty(data.AuthTyp) ? "AzureAppService" : data.AuthTyp,
            nameType: data.NameTyp,
            roleType: data.RoleTyp);

        return new ClaimsPrincipal(identity);
    }

    private sealed record ClientPrincipalData(
        [property: JsonPropertyName("auth_typ")] string? AuthTyp,
        [property: JsonPropertyName("claims")] List<ClientPrincipalClaim>? Claims,
        [property: JsonPropertyName("name_typ")] string? NameTyp,
        [property: JsonPropertyName("role_typ")] string? RoleTyp);

    private sealed record ClientPrincipalClaim(
        [property: JsonPropertyName("typ")] string? Typ,
        [property: JsonPropertyName("val")] string? Val);
}
