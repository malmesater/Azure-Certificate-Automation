using AutoCert.Entra;

using Azure.Security.KeyVault.Certificates;

namespace AutoCert.App.Services.Entra;

public sealed partial class GraphEntraDirectoryService
{
    /// <summary>
    /// Certificate-credential counterpart to the secret branch of <see cref="EvaluateAndRotateAsync"/>.
    /// </summary>
    /// <remarks>
    /// Unlike secrets, this never calls Graph's <c>addKey</c>/<c>removeKey</c> service actions —
    /// <c>addKey</c> requires a "proof" JWT signed with the private key of an existing certificate
    /// already on the object, which the bot never holds (and apps with zero existing certificates
    /// can't use it at all; see the "Update application" operation's own documentation for that
    /// escape hatch). Instead this reads and PATCHes the <c>keyCredentials</c> collection directly
    /// — the "Update application"/"Update serviceprincipal" operations explicitly support that for
    /// <c>keyCredentials</c> (their only documented PATCH restriction is on <c>passwordCredential</c>),
    /// and it requires no proof of possession. Because a collection PATCH replaces the entire
    /// property, every untouched existing entry (including its raw certificate bytes) has to be
    /// round-tripped alongside whatever is being added or removed — see <see cref="GetKeyCredentialsAsync"/>.
    /// </remarks>
    private async Task<EntraCredentialRotationResult> EvaluateAndRotateCertificateAsync(
        EntraCredentialTarget target, DateTimeOffset startedAtUtc, bool force, CancellationToken cancellationToken)
    {
        try
        {
            // 1. Clean up a previous certificate once it's safely past its own expiry — mirrors
            // the secret branch's grace-period handling.
            if (!string.IsNullOrWhiteSpace(target.PendingRemovalKeyId) &&
                target.PendingRemovalExpiresAtUtc is { } pendingExpiry &&
                startedAtUtc >= pendingExpiry.AddDays(RemovalGraceDays))
            {
                var steps = new List<EntraCredentialStep>();

                if (Guid.TryParse(target.PendingRemovalKeyId, out var pendingKeyId))
                {
                    await RemoveKeyCredentialAsync(target, pendingKeyId, cancellationToken).ConfigureAwait(false);
                    steps.Add(new EntraCredentialStep("remove-previous-certificate", EntraCredentialOutcome.Succeeded, $"keyId {pendingKeyId}"));
                }

                return EntraCredentialRotationResult.PendingRemovalCompleted(target, startedAtUtc, steps);
            }

            // 2. Attach the source certificate's current public bytes once the previously
            // attached one is close to expiring (or immediately, when force is requested, or when
            // nothing has ever been attached yet) — but only when nothing is already awaiting removal.
            var dueAtUtc = target.CurrentExpiresAtUtc?.AddDays(-target.RotateWithinDays);
            var isDue = force || dueAtUtc is null || startedAtUtc >= dueAtUtc;

            if (!string.IsNullOrWhiteSpace(target.PendingRemovalKeyId))
            {
                return EntraCredentialRotationResult.Skip(
                    target,
                    startedAtUtc,
                    $"A previous certificate (keyId {target.PendingRemovalKeyId}) is still pending removal until {target.PendingRemovalExpiresAtUtc?.AddDays(RemovalGraceDays):yyyy-MM-dd}.");
            }

            if (!isDue)
            {
                return EntraCredentialRotationResult.Skip(target, startedAtUtc, $"Not due for rotation until {dueAtUtc:yyyy-MM-dd}.");
            }

            if (string.IsNullOrWhiteSpace(target.CertificateName))
            {
                throw new InvalidOperationException("This registration has no source certificate configured.");
            }

            KeyVaultCertificateWithPolicy sourceCertificate = await _certificateClient
                .GetCertificateAsync(target.CertificateName, cancellationToken)
                .ConfigureAwait(false);

            var newDisplayName = $"AutoCertBot {target.CertificateName} {startedAtUtc:yyyy-MM-ddTHH-mm-ss}";
            var newEndDateTime = sourceCertificate.Properties.ExpiresOn ?? startedAtUtc.AddYears(1);

            var newKeyId = await AddKeyCredentialAsync(
                target, sourceCertificate.Cer, newDisplayName, startedAtUtc, newEndDateTime, cancellationToken).ConfigureAwait(false);

            return EntraCredentialRotationResult.CredentialAdded(
                target,
                startedAtUtc,
                newKeyId,
                newEndDateTime,
                [new EntraCredentialStep("add-certificate", EntraCredentialOutcome.Succeeded, $"keyId {newKeyId}, source certificate {target.CertificateName}")]);
        }
        catch (Exception ex)
        {
            LogRotationFailed(_logger, ex, target.ObjectId, target.Id);
            return EntraCredentialRotationResult.Failure(target, startedAtUtc, ex.Message);
        }
    }
}
