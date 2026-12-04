using AutoCert.Entra;

using Azure.Security.KeyVault.Certificates;

namespace AutoCert.App.Services.Entra;

public sealed partial class GraphEntraDirectoryService
{
    public async Task<EntraCredentialSummary?> GetAppProxyCertificateAsync(string objectId, bool isSubTenant, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);

        var betaClient = isSubTenant ? _subTenantBetaGraphClient : _betaGraphClient;

        if (betaClient is null)
        {
            return null;
        }

        try
        {
            var application = await betaClient.Applications[objectId].GetAsync(config =>
            {
                config.QueryParameters.Select = ["onPremisesPublishing"];
            }, cancellationToken).ConfigureAwait(false);

            var metadata = application?.OnPremisesPublishing?.VerifiedCustomDomainCertificatesMetadata;

            // Null when the app isn't published on a verified custom domain (default
            // *.msappproxy.net domain, or App Proxy not configured at all) — Microsoft's own
            // wildcard certificate covers that case, so there's nothing here for the bot to manage.
            if (metadata is null)
            {
                return null;
            }

            var keyId = application?.OnPremisesPublishing?.VerifiedCustomDomainKeyCredential?.KeyId?.ToString() ?? string.Empty;

            return new EntraCredentialSummary(
                keyId,
                EntraCredentialType.AppProxyCertificate,
                "App Proxy custom domain certificate",
                null,
                metadata.ExpiryDate);
        }
        catch (Exception ex)
        {
            LogAppProxyCertificateReadFailed(_logger, ex, objectId);
            return null;
        }
    }

    /// <summary>
    /// App Proxy custom-domain certificate counterpart to <see cref="EvaluateAndRotateCertificateAsync"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only applies to <see cref="EntraCredentialKind.AppRegistration"/> targets — <c>onPremisesPublishing</c>
    /// lives on the <c>application</c> resource, not <c>servicePrincipal</c>. Unlike the generic
    /// certificate branch, Graph holds only a single <c>verifiedCustomDomainKeyCredential</c> slot
    /// (not a collection), so there is no append/grace-period/remove lifecycle — a due rotation
    /// atomically replaces it in one PATCH, and that PATCH must contain <b>only</b>
    /// <c>onPremisesPublishing</c> ("Update application" explicitly documents that this property
    /// can't be updated in the same request as other application properties).
    /// </para>
    /// <para>
    /// Requires the full PFX (including private key) rather than just the public certificate,
    /// since App Proxy's edge needs the private key to terminate TLS for the custom domain — Key
    /// Vault exposes a certificate's PFX form through the Secrets API under the same name. The
    /// Graph-facing steps live in <c>GraphEntraDirectoryService.AppProxyGraph.cs</c>.
    /// </para>
    /// </remarks>
    private async Task<EntraCredentialRotationResult> EvaluateAndReplaceAppProxyCertificateAsync(
        EntraCredentialTarget target, DateTimeOffset startedAtUtc, bool force, CancellationToken cancellationToken)
    {
        try
        {
            if (target.Kind != EntraCredentialKind.AppRegistration)
            {
                throw new InvalidOperationException("App Proxy certificates only apply to App Registrations, not Enterprise Applications.");
            }

            if (string.IsNullOrWhiteSpace(target.CertificateName))
            {
                throw new InvalidOperationException("This registration has no source certificate configured.");
            }

            // Single slot, atomically replaced by Graph — there is nothing to clean up
            // afterwards, so (unlike EvaluateAndRotateCertificateAsync) this never checks or sets
            // PendingRemovalKeyId; a due replacement always proceeds straight to the PATCH.
            var dueAtUtc = target.CurrentExpiresAtUtc?.AddDays(-target.RotateWithinDays);

            if (!(force || dueAtUtc is null || startedAtUtc >= dueAtUtc))
            {
                return EntraCredentialRotationResult.Skip(target, startedAtUtc, $"Not due for rotation until {dueAtUtc:yyyy-MM-dd}.");
            }

            KeyVaultCertificateWithPolicy sourceCertificate = await _certificateClient
                .GetCertificateAsync(target.CertificateName, cancellationToken)
                .ConfigureAwait(false);

            var newEndDateTime = sourceCertificate.Properties.ExpiresOn ?? startedAtUtc.AddYears(1);

            using var pfx = await ExportPasswordProtectedPfxAsync(target.CertificateName, cancellationToken).ConfigureAwait(false);

            var betaClient = GetBetaWriteClient(target);

            await EnsureCertificateCoversCustomDomainAsync(betaClient, target, pfx.Certificate, cancellationToken).ConfigureAwait(false);
            await PatchAppProxyCertificateAsync(betaClient, target, pfx, cancellationToken).ConfigureAwait(false);

            var newKeyId = await ReadAppProxyKeyIdAsync(betaClient, target.ObjectId, cancellationToken).ConfigureAwait(false);

            return EntraCredentialRotationResult.CredentialReplaced(
                target,
                startedAtUtc,
                newKeyId,
                newEndDateTime,
                [new EntraCredentialStep("replace-app-proxy-certificate", EntraCredentialOutcome.Succeeded, $"keyId {newKeyId}, source certificate {target.CertificateName}")]);
        }
        // Caught ahead of the generic Exception handler below so a Graph failure carries its error
        // code, message, HTTP status and (when Graph returns one) request-id into LastError/the
        // webhook/ServiceNow/email notifications — not just a bare exception message. This is the
        // same information GetAppProxyApplications.cs already surfaces for listing failures.
        catch (Microsoft.Graph.Beta.Models.ODataErrors.ODataError ex)
        {
            var error = DescribeAppProxyGraphError(target, ex);
            LogRotationFailed(_logger, ex, target.ObjectId, target.Id);
            return EntraCredentialRotationResult.Failure(target, startedAtUtc, error);
        }
        catch (Exception ex)
        {
            LogRotationFailed(_logger, ex, target.ObjectId, target.Id);
            return EntraCredentialRotationResult.Failure(target, startedAtUtc, ex.Message);
        }
    }
}
