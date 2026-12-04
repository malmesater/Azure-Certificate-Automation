using AutoCert.Entra;

using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Orchestration;

/// <summary>
/// Rotates a single <see cref="EntraCredentialTarget"/>: fetches the registration, calls the
/// Graph-backed rotation (which writes the raw secret straight into Key Vault without it ever
/// touching orchestration history), persists the new bookkeeping, and fires the webhook.
/// </summary>
public partial class EntraCredentialRotationOrchestrator
{
    [Function(nameof(RotateCredential))]
    public async Task<EntraCredentialRotationResult> RotateCredential(
        [OrchestrationTrigger] TaskOrchestrationContext context,
        RotateCredentialInput input)
    {
        var logger = context.CreateReplaySafeLogger<EntraCredentialRotationOrchestrator>();

        var target = await context.CallActivityAsync<EntraCredentialTarget>(nameof(EntraCredentialActivities.GetTarget), input);

        // Deliberately no retry policy: Graph's addPassword/removePassword calls are not
        // idempotent, so blindly retrying a timed-out-but-actually-succeeded call could leave an
        // orphaned extra secret behind (add) or throw on an already-removed keyId (remove). A
        // failed attempt can simply be retried by the caller (or the next scheduled sweep), which
        // starts a brand-new evaluation with full context instead of an ambiguous retry.
        var result = await context.CallActivityAsync<EntraCredentialRotationResult>(
            nameof(EntraCredentialActivities.RotateCredentialActivity),
            new RotateCredentialActivityInput(target, input.Force));

        await context.CallActivityAsync(nameof(EntraCredentialActivities.PersistRotationOutcome), new PersistRotationOutcomeInput(target, result));

        await context.CallActivityAsync(nameof(EntraCredentialActivities.SendRotationWebhook), new SendRotationWebhookInput(target, result));

        if (result.Outcome == EntraCredentialOutcome.Failed)
        {
            LogRotationFailed(logger, target.ObjectId, target.Id, result.Error);
        }
        else
        {
            LogRotationCompleted(logger, target.ObjectId, target.Id, result.Outcome);
        }

        return result;
    }

    [LoggerMessage(LogLevel.Error, "Entra credential rotation failed. ObjectId: {ObjectId}. Id: {Id}. Error: {Error}")]
    private static partial void LogRotationFailed(ILogger logger, string objectId, string id, string? error);

    [LoggerMessage(LogLevel.Information, "Entra credential rotation completed. ObjectId: {ObjectId}. Id: {Id}. Outcome: {Outcome}")]
    private static partial void LogRotationCompleted(ILogger logger, string objectId, string id, EntraCredentialOutcome outcome);
}

/// <summary>Input for <see cref="EntraCredentialRotationOrchestrator.RotateCredential"/> and <see cref="EntraCredentialActivities.GetTarget"/>.</summary>
/// <param name="Force">
/// When <c>true</c>, adds a new credential immediately regardless of how long until the current
/// one expires (the manual "Rotate now" UI action). When <c>false</c> (the default, used by the
/// scheduled sweep), a new credential is only added once it's actually due.
/// </param>
public sealed record RotateCredentialInput(string ObjectId, string Id, bool Force = false);

/// <summary>Input for <see cref="EntraCredentialActivities.RotateCredentialActivity"/>.</summary>
public sealed record RotateCredentialActivityInput(EntraCredentialTarget Target, bool Force);

/// <summary>Input for <see cref="EntraCredentialActivities.PersistRotationOutcome"/>.</summary>
public sealed record PersistRotationOutcomeInput(EntraCredentialTarget Target, EntraCredentialRotationResult Result);

/// <summary>Input for <see cref="EntraCredentialActivities.SendRotationWebhook"/>.</summary>
public sealed record SendRotationWebhookInput(EntraCredentialTarget Target, EntraCredentialRotationResult Result);
