using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

using AutoCert.App.Infrastructure;
using AutoCert.Entra;

using Microsoft.Extensions.Logging;
using Microsoft.Kiota.Abstractions.Serialization;

namespace AutoCert.App.Services.Entra;

public sealed partial class GraphEntraDirectoryService
{
    /// <summary>
    /// A Key Vault certificate re-exported as a PFX protected by a one-shot random password.
    /// </summary>
    /// <remarks>
    /// Entra requires a real (non-empty) password on the PFX for
    /// <c>verifiedCustomDomainKeyCredential</c>/<c>verifiedCustomDomainPasswordCredential</c> — an
    /// empty password is rejected. This bot's own ACME-issued Key Vault certificates are stored as
    /// password-less PFX, so they have to be re-exported under a freshly generated password,
    /// exactly like the confirmed-working reference script
    /// (<c>agents/app proxy/Invoke-AppProxyCertRotation.ps1</c>). The password only exists in
    /// memory for the duration of the single upload call that consumes it.
    /// </remarks>
    private sealed class PasswordProtectedPfx(X509Certificate2 certificate, byte[] bytes, string password) : IDisposable
    {
        public X509Certificate2 Certificate { get; } = certificate;

        public byte[] Bytes { get; } = bytes;

        public string Password { get; } = password;

        public void Dispose() => Certificate.Dispose();
    }

    /// <summary>Reads <paramref name="certificateName"/>'s PFX form from Key Vault and re-exports it under a fresh random password.</summary>
    private async Task<PasswordProtectedPfx> ExportPasswordProtectedPfxAsync(string certificateName, CancellationToken cancellationToken)
    {
        var pfxSecret = await _secretClient
            .GetSecretAsync(certificateName, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        var certificate = X509CertificateLoader.LoadPkcs12(
            Convert.FromBase64String(pfxSecret.Value.Value), password: null, X509KeyStorageFlags.Exportable);

        var password = GenerateRandomPfxPassword();
        return new PasswordProtectedPfx(certificate, certificate.Export(X509ContentType.Pfx, password), password);
    }

    /// <summary>
    /// Pre-flight check: Graph rejects the PATCH with a terse "Bad Certificate Request" (code
    /// <c>InvalidCertificate_HostNameMismatch</c>) when the certificate's CN/SAN entries don't
    /// cover this app's custom domain — a wrong certificate-to-target mapping is a far more likely
    /// everyday cause than a Graph/SDK bug, and that error alone gives no hint which domain or SAN
    /// it compared. Checking locally first fails fast with the actual domain and SAN list instead.
    /// </summary>
    private static async Task EnsureCertificateCoversCustomDomainAsync(
        Microsoft.Graph.Beta.GraphServiceClient betaClient,
        EntraCredentialTarget target,
        X509Certificate2 certificate,
        CancellationToken cancellationToken)
    {
        var currentApplication = await betaClient.Applications[target.ObjectId].GetAsync(config =>
        {
            config.QueryParameters.Select = ["onPremisesPublishing"];
        }, cancellationToken).ConfigureAwait(false);

        var externalUrl = currentApplication?.OnPremisesPublishing?.ExternalUrl;

        if (string.IsNullOrWhiteSpace(externalUrl) || !Uri.TryCreate(externalUrl, UriKind.Absolute, out var externalUri))
        {
            return;
        }

        if (!CertificateSubjectNames.CoversHost(certificate, externalUri.Host))
        {
            throw new InvalidOperationException(
                $"Certificate '{target.CertificateName}' (SANs: {string.Join(", ", CertificateSubjectNames.GetDnsNames(certificate))}) does not cover " +
                $"this app's custom domain '{externalUri.Host}'. Check the certificate-to-target mapping for this rotation " +
                "registration — this is the most common cause of Graph's InvalidCertificate_HostNameMismatch error.");
        }
    }

    /// <summary>
    /// PATCHes the app's <c>onPremisesPublishing.verifiedCustomDomain*Credential</c> pair with a raw,
    /// untyped JSON body.
    /// </summary>
    /// <remarks>
    /// Three previous rounds (see CHANGE.md [2.6.3.4]-[2.6.4.1]) each hand-patched the typed Kiota
    /// beta SDK model (<c>Application</c>/<c>KeyCredential</c>) to stop it from emitting some extra
    /// <c>@odata.type</c>/property the confirmed-working reference script never sends — and the exact
    /// same class of error ("expected a string for ODataType value") recurred anyway. Rather than
    /// patch the typed model a fourth time, this sends a body whose shape matches the reference
    /// script's hashtable (<c>agents/app proxy/Invoke-AppProxyCertRotation.ps1</c>'s <c>$params</c> —
    /// do not touch that script) byte-for-byte: only <c>type</c>/<c>value</c> under
    /// <c>verifiedCustomDomainKeyCredential</c> and <c>value</c> under
    /// <c>verifiedCustomDomainPasswordCredential</c>, no <c>@odata.type</c> anywhere. This removes
    /// the whole bug class instead of chasing its next symptom.
    /// </remarks>
    private async Task PatchAppProxyCertificateAsync(
        Microsoft.Graph.Beta.GraphServiceClient betaClient,
        EntraCredentialTarget target,
        PasswordProtectedPfx pfx,
        CancellationToken cancellationToken)
    {
        var requestBodyJson = JsonSerializer.Serialize(new
        {
            onPremisesPublishing = new
            {
                verifiedCustomDomainKeyCredential = new
                {
                    type = "X509CertAndPassword",
                    value = Convert.ToBase64String(pfx.Bytes)
                },
                verifiedCustomDomainPasswordCredential = new
                {
                    value = pfx.Password
                }
            }
        });

        // Debug-only: log the exact JSON body about to be PATCHed to Graph's beta endpoint,
        // with the certificate/password "value" fields redacted (never log secret material).
        if (_logger.IsEnabled(LogLevel.Debug))
        {
            var redactedBodyJson = JsonSerializer.Serialize(new
            {
                onPremisesPublishing = new
                {
                    verifiedCustomDomainKeyCredential = new { type = "X509CertAndPassword", value = "<redacted>" },
                    verifiedCustomDomainPasswordCredential = new { value = "<redacted>" }
                }
            });
            LogAppProxyPatchRequestBody(_logger, target.ObjectId, redactedBodyJson);
        }

        // Reuse the Kiota-generated request builder purely to get the correct URL/path
        // parameters/headers (the dummy Application body's own serialized content is
        // immediately discarded below via SetStreamContent), then send the raw JSON body above
        // through the same RequestAdapter — and the same "XXX" -> ODataError error mapping —
        // the generated PatchAsync(Application) itself uses, so failure handling stays
        // identical to every other Graph call in this class; only the outgoing bytes differ.
        var requestInfo = betaClient.Applications[target.ObjectId]
            .ToPatchRequestInformation(new Microsoft.Graph.Beta.Models.Application());
        requestInfo.SetStreamContent(new MemoryStream(Encoding.UTF8.GetBytes(requestBodyJson)), "application/json");

        var errorMapping = new Dictionary<string, ParsableFactory<IParsable>>
        {
            ["XXX"] = Microsoft.Graph.Beta.Models.ODataErrors.ODataError.CreateFromDiscriminatorValue
        };

        await betaClient.RequestAdapter
            .SendAsync(requestInfo, Microsoft.Graph.Beta.Models.Application.CreateFromDiscriminatorValue, errorMapping, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Re-reads the app's newly assigned <c>verifiedCustomDomainKeyCredential.keyId</c>. Azure
    /// AD/Graph directory replication is eventually consistent, so this retries a few times before
    /// giving up and returning an empty id (mirrors <see cref="AddKeyCredentialAsync"/>).
    /// </summary>
    private static async Task<string> ReadAppProxyKeyIdAsync(
        Microsoft.Graph.Beta.GraphServiceClient betaClient, string objectId, CancellationToken cancellationToken)
    {
        const int MaxAttempts = 5;

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var refreshed = await betaClient.Applications[objectId].GetAsync(config =>
            {
                config.QueryParameters.Select = ["onPremisesPublishing"];
            }, cancellationToken).ConfigureAwait(false);

            if (refreshed?.OnPremisesPublishing?.VerifiedCustomDomainKeyCredential?.KeyId?.ToString() is { } keyId)
            {
                return keyId;
            }

            if (attempt < MaxAttempts)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt), cancellationToken).ConfigureAwait(false);
            }
        }

        return string.Empty;
    }
}
