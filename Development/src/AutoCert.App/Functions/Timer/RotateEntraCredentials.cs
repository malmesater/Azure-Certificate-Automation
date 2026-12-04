using AutoCert.App.Functions.Orchestration;
using AutoCert.Entra.Registry;

using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Timer;

/// <summary>
/// Daily sweep that evaluates every enabled <see cref="AutoCert.Entra.EntraCredentialTarget"/>
/// for rotation/cleanup, via <see cref="EntraCredentialRotationOrchestrator.RotateCredential"/>.
/// Each run is a no-op (returns <c>Skipped</c>) unless the target's current credential is within
/// its <c>RotateWithinDays</c> window of expiring, or a previous credential's grace period has
/// elapsed — see <see cref="AutoCert.App.Services.Entra.GraphEntraDirectoryService.EvaluateAndRotateAsync"/>
/// for the exact due-date logic.
/// </summary>
public partial class RotateEntraCredentials(
    IEntraCredentialRegistry registry,
    ILogger<RotateEntraCredentials> logger)
{
    [Function($"{nameof(RotateEntraCredentials)}_{nameof(Timer)}")]
    public async Task Timer([TimerTrigger("0 0 2 * * *")] TimerInfo timer, [DurableClient] DurableTaskClient starter)
    {
        var started = 0;
        var running = 0;
        var skipped = 0;

        var targets = await registry.GetAllAsync();

        foreach (var target in targets)
        {
            if (!target.Enabled)
            {
                skipped++;
                continue;
            }

            var instance = await starter.GetInstanceAsync(target.Id, getInputsAndOutputs: false);

            if (!ShouldStart(instance))
            {
                running++;
                continue;
            }

            await starter.ScheduleNewOrchestrationInstanceAsync(
                nameof(EntraCredentialRotationOrchestrator.RotateCredential),
                new RotateCredentialInput(target.ObjectId, target.Id),
                new StartOrchestrationOptions
                {
                    InstanceId = target.Id
                });

            started++;

            LogSweepStarted(logger, target.ObjectId, target.Id);
        }

        LogSweepEnsured(logger, started, running, skipped);
    }

    private static bool ShouldStart(OrchestrationMetadata? instance)
    {
        return instance is null ||
               instance.RuntimeStatus is OrchestrationRuntimeStatus.Completed or
                   OrchestrationRuntimeStatus.Failed or
                   OrchestrationRuntimeStatus.Terminated;
    }

    [LoggerMessage(LogLevel.Information, "Entra credential rotation evaluation started. ObjectId: {ObjectId}. Id: {Id}")]
    private static partial void LogSweepStarted(ILogger logger, string objectId, string id);

    [LoggerMessage(LogLevel.Information, "Entra credential rotation sweep ensured. Started: {Started}. Running: {Running}. Skipped: {Skipped}")]
    private static partial void LogSweepEnsured(ILogger logger, int started, int running, int skipped);
}
