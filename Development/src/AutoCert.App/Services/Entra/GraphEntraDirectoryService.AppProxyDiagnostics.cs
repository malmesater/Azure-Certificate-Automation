using System.Security.Cryptography;

using AutoCert.Entra;

namespace AutoCert.App.Services.Entra;

public sealed partial class GraphEntraDirectoryService
{
    /// <summary>
    /// Builds a rich failure message from a Graph <c>ODataError</c> raised by the App Proxy
    /// certificate PATCH — error code, message, HTTP status, which tenant (home vs. sub-tenant),
    /// and Graph's own <c>request-id</c>/<c>client-request-id</c> response header when present, plus
    /// a short actionable hint for the failure modes seen in practice. This string is what ends up
    /// in <see cref="EntraCredentialTarget.LastError"/> and every failure notification channel, so
    /// it needs to be enough to diagnose from there alone — see docs/setup/entra-id/installation.md.
    /// </summary>
    private static string DescribeAppProxyGraphError(EntraCredentialTarget target, Microsoft.Graph.Beta.Models.ODataErrors.ODataError error)
    {
        var tenantLabel = target.IsSubTenant ? "sub-tenant" : "home tenant";
        var code = error.Error?.Code ?? "unknown";
        var message = error.Error?.Message ?? error.Message;
        var requestId = GetFirstHeaderValue(error.ResponseHeaders, "request-id") ?? GetFirstHeaderValue(error.ResponseHeaders, "client-request-id");

        var hint = code switch
        {
            "InvalidCertificate_HostNameMismatch" =>
                " The certificate's CN/SAN entries don't cover this app's custom domain. The bot checks this locally before " +
                "sending the PATCH when it can read the app's current domain — if that check didn't catch it, the domain may " +
                "have changed, or the local check couldn't run; verify the certificate's SAN list against the app's custom domain.",
            _ when error.ResponseStatusCode == 403 =>
                " This usually means the bot's identity isn't an Owner of this application object yet — Application.ReadWrite.OwnedBy alone isn't enough for onPremisesPublishing writes; see docs/setup/entra-id/installation.md.",
            _ => string.Empty
        };

        var detail = $"Graph PATCH onPremisesPublishing failed ({tenantLabel}, HTTP {error.ResponseStatusCode}, code {code}): {message}{hint}";
        return requestId is null ? detail : $"{detail} [request-id {requestId}]";
    }

    private static string? GetFirstHeaderValue(IDictionary<string, IEnumerable<string>>? headers, string name) =>
        headers is not null && headers.TryGetValue(name, out var values) ? values.FirstOrDefault() : null;

    /// <summary>
    /// Generates a cryptographically random password used once to protect the re-exported PFX
    /// sent to Graph for a <see cref="EntraCredentialType.AppProxyCertificate"/> replacement — see
    /// <see cref="EvaluateAndReplaceAppProxyCertificateAsync"/>. Never logged or persisted; exists
    /// only in memory for the duration of that single upload call.
    /// </summary>
    private static string GenerateRandomPfxPassword(int length = 32)
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%^&*-_=+";
        var bytes = new byte[length];
        RandomNumberGenerator.Fill(bytes);

        return string.Create(length, bytes, static (span, state) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = chars[state[i] % chars.Length];
            }
        });
    }
}
