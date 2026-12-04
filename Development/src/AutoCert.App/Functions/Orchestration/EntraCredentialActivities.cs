using AutoCert.App.Models;
using AutoCert.App.Notifications;
using AutoCert.App.Services;
using AutoCert.Entra;
using AutoCert.Entra.Registry;

using Azure;
using Azure.Security.KeyVault.Secrets;

using Microsoft.Azure.Functions.Worker;

namespace AutoCert.App.Functions.Orchestration;

/// <summary>
/// Activities executed by the <see cref="EntraCredentialRotationOrchestrator"/>: loading the
/// target registration, performing the Graph rotation (mirroring the raw secret into Key Vault
/// along the way), persisting the resulting bookkeeping, and notifying the configured webhook.
/// </summary>
public class EntraCredentialActivities(
    IEntraCredentialRegistry registry,
    IEntraDirectoryService directoryService,
    SecretClient secretClient,
    WebhookInvoker webhookInvoker,
    ServiceDeskInvoker serviceDeskInvoker,
    EmailInvoker emailInvoker,
    ComplianceReportingService complianceReportingService)
{
    /// <summary>Loads the target registration. Throws <see cref="PreconditionException"/> when it can't be found.</summary>
    [Function(nameof(GetTarget))]
    public async Task<EntraCredentialTarget> GetTarget([ActivityTrigger] RotateCredentialInput input)
    {
        var target = await registry.GetAsync(input.ObjectId, input.Id)
            ?? throw new PreconditionException($"Entra credential target '{input.Id}' for object '{input.ObjectId}' was not found.");

        return target;
    }

    /// <summary>
    /// Evaluates and, if due, performs one rotation action for the target (adding a new secret or
    /// cleaning up a previous one past its grace period). The raw secret value (when a new one is
    /// generated) is written directly to Key Vault inside the callback passed to
    /// <see cref="IEntraDirectoryService.EvaluateAndRotateAsync"/> — it never becomes part of this
    /// activity's return value, and therefore never becomes part of the orchestration's persisted
    /// history.
    /// </summary>
    [Function(nameof(RotateCredentialActivity))]
    public Task<EntraCredentialRotationResult> RotateCredentialActivity([ActivityTrigger] RotateCredentialActivityInput input)
    {
        return directoryService.EvaluateAndRotateAsync(
            input.Target,
            (secretValue, cancellationToken) => secretClient.SetSecretAsync($"entra-{input.Target.AppId}", secretValue, cancellationToken),
            input.Force);
    }

    /// <summary>Persists the rotation outcome (and any current/pending-removal credential bookkeeping change) back to the registry.</summary>
    [Function(nameof(PersistRotationOutcome))]
    public async Task PersistRotationOutcome([ActivityTrigger] PersistRotationOutcomeInput input)
    {
        var (target, result) = input;

        try
        {
            await registry.UpdateAsync(target.WithLastRun(result));
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            // The target was deleted while this rotation was in flight. The registry deliberately
            // refuses to re-create a deleted row (see TableStorageEntraCredentialRegistry.UpdateAsync),
            // and there is no bookkeeping left to persist onto a registration that no longer exists —
            // but the rotation itself did happen, so the compliance event below must still be
            // published rather than lost to a failed activity.
        }

        await PublishRotationEventAsync(target, result);
    }

    /// <summary>
    /// Publishes a compliance event for a rotation evaluation — runs on every evaluation (nothing
    /// due, a failure, or an actual rotation), not just successful rotations, giving the same
    /// "latest known status" inventory coverage <c>CertificateActivities.EvaluateCertificateRenewal</c>
    /// gives certificates. <see cref="ComplianceEvent.WithinSlaWindow"/> is only meaningful when a
    /// credential was actually added/replaced and there was a previous one to compare against — it
    /// records whether that happened before the previous credential's own expiry.
    /// </summary>
    private Task PublishRotationEventAsync(EntraCredentialTarget target, EntraCredentialRotationResult result)
    {
        var rotated = result.Outcome == EntraCredentialOutcome.Succeeded
            && result.Action is EntraCredentialRotationAction.CredentialAdded or EntraCredentialRotationAction.CredentialReplaced;

        return complianceReportingService.PublishAsync(new ComplianceEvent
        {
            TimeGenerated = result.CompletedAtUtc,
            EventType = "SecretRotationEvaluated",
            ResourceType = "Secret",
            ResourceName = string.IsNullOrEmpty(target.DisplayName) ? target.ObjectId : target.DisplayName,
            TargetId = target.Id,
            TargetType = target.CredentialType.ToString(),
            Outcome = result.Outcome.ToString(),
            ExpiresOnUtc = result.NewExpiresAtUtc ?? target.CurrentExpiresAtUtc,
            WithinSlaWindow = rotated && target.CurrentExpiresAtUtc is not null
                ? target.CurrentExpiresAtUtc > result.CompletedAtUtc
                : null,
            ErrorMessage = result.Error
        });
    }

    /// <summary>Sends a webhook only when a new credential was actually added, or the attempt failed — the pending-removal cleanup and "nothing due" cases are routine housekeeping, not notification-worthy.</summary>
    [Function(nameof(SendRotationWebhook))]
    public Task SendRotationWebhook([ActivityTrigger] SendRotationWebhookInput input)
    {
        var (target, result) = input;

        return result switch
        {
            { Outcome: EntraCredentialOutcome.Failed } =>
                Task.WhenAll(
                    webhookInvoker.SendCredentialRotationFailedEventAsync(target.DisplayName, target.ObjectId, result.Error ?? "Unknown error."),
                    serviceDeskInvoker.SendCredentialRotationFailedEventAsync(target.DisplayName, target.ObjectId, result.Error ?? "Unknown error."),
                    emailInvoker.SendCredentialRotationFailedEventAsync(target.DisplayName, target.ObjectId, result.Error ?? "Unknown error.")),
            { Outcome: EntraCredentialOutcome.Succeeded, Action: EntraCredentialRotationAction.CredentialAdded } =>
                Task.WhenAll(
                    webhookInvoker.SendCredentialRotatedEventAsync(target.DisplayName, target.ObjectId, result.NewExpiresAtUtc),
                    serviceDeskInvoker.SendCredentialRotatedEventAsync(target.DisplayName, target.ObjectId, result.NewExpiresAtUtc),
                    emailInvoker.SendCredentialRotatedEventAsync(target.DisplayName, target.ObjectId, result.NewExpiresAtUtc)),
            { Outcome: EntraCredentialOutcome.Succeeded, Action: EntraCredentialRotationAction.CredentialReplaced } =>
                Task.WhenAll(
                    webhookInvoker.SendCredentialRotatedEventAsync(target.DisplayName, target.ObjectId, result.NewExpiresAtUtc),
                    serviceDeskInvoker.SendCredentialRotatedEventAsync(target.DisplayName, target.ObjectId, result.NewExpiresAtUtc),
                    emailInvoker.SendCredentialRotatedEventAsync(target.DisplayName, target.ObjectId, result.NewExpiresAtUtc)),
            _ => Task.CompletedTask
        };
    }
}
