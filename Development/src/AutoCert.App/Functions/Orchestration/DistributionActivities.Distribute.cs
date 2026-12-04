
using AutoCert.App.Models;
using AutoCert.Distribution;

using Azure;

using Microsoft.Azure.Functions.Worker;
namespace AutoCert.App.Functions.Orchestration;

public partial class DistributionActivities
{
    /// <summary>Invokes the correct <see cref="ICertificateDistributor"/> for a single target.</summary>
    [Function(nameof(DistributeToTarget))]
    public async Task<DistributionResult> DistributeToTarget([ActivityTrigger] DistributeToTargetInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Context);
        ArgumentNullException.ThrowIfNull(input.Target);

        var distributor = distributors.FirstOrDefault(d => d.CanHandle(input.Target))
            ?? throw new InvalidOperationException($"No distributor is registered for target type '{input.Target.TargetType}'.");

        LogDistributionStarted(logger, input.Context.CertificateName, input.Target.TargetType, input.Target.Id);

        // Best-effort: mark the row "running" before the attempt actually starts, so the web UI
        // reflects reality (and drops any stale LastError from a previous failed attempt) for the
        // whole duration of the push rather than only once it finishes. A failure to persist this
        // marker must not abort the actual distribution attempt.
        await TryPersistLastRunAsync(input.Target, DistributionOutcome.Running, DateTimeOffset.UtcNow, null);

        DistributionResult result;

        try
        {
            result = await distributor.DistributeAsync(input.Context, input.Target);

            switch (result.Outcome)
            {
                case DistributionOutcome.Succeeded:
                    LogDistributionSucceeded(logger, input.Target.Id, result.Duration.TotalMilliseconds);
                    break;
                case DistributionOutcome.Skipped:
                    LogDistributionSkipped(logger, input.Target.Id, result.Steps.FirstOrDefault(step => step.Outcome == DistributionOutcome.Skipped)?.Detail ?? "(no reason given)");
                    break;
                case DistributionOutcome.Failed:
                    LogDistributionFailed(logger, input.Target.Id, result.Error ?? "(no detail)");
                    break;
            }
        }
        catch (Exception ex)
        {
            LogDistributionThrew(logger, ex, input.Target.Id);
            result = DistributionResult.Failure(input.Target, DateTimeOffset.UtcNow, ex.Message);
        }

        await TryPersistLastRunAsync(input.Target, result.Outcome, result.CompletedAtUtc, result.Error);

        await PublishDistributionEventAsync(input.Context, input.Target, result);

        return result;
    }

    /// <summary>
    /// Resumes polling a distributor's long-running Azure operation, previously started by
    /// <see cref="DistributeToTarget"/>. Called by <c>CertificateDistributionOrchestrator</c> from
    /// a durable-timer poll loop — see <see cref="ICertificateDistributor.CheckStatusAsync"/>.
    /// </summary>
    [Function(nameof(CheckDistributionStatus))]
    public async Task<DistributionResult> CheckDistributionStatus([ActivityTrigger] CheckDistributionStatusInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Context);
        ArgumentNullException.ThrowIfNull(input.Target);

        var distributor = distributors.FirstOrDefault(d => d.CanHandle(input.Target))
            ?? throw new InvalidOperationException($"No distributor is registered for target type '{input.Target.TargetType}'.");

        DistributionResult result;

        try
        {
            result = await distributor.CheckStatusAsync(input.Context, input.Target, input.ResumeToken, input.StartedAtUtc);

            // Deadline is this activity's call, not the distributor's — CheckStatusAsync only
            // knows how to ask Azure "are you done", not how long is too long to keep asking.
            if (result.Outcome == DistributionOutcome.InProgress && DateTimeOffset.UtcNow >= input.DeadlineUtc)
            {
                LogDistributionTimedOut(logger, input.Target.Id, input.DeadlineUtc);
                result = DistributionResult.Failure(
                    input.Target,
                    input.StartedAtUtc,
                    $"Gave up waiting for the Azure operation to finish after repeated checks (deadline {input.DeadlineUtc:O}). It may still complete on Azure's side — verify the target resource directly, then retry distribution if needed.");
            }

            switch (result.Outcome)
            {
                case DistributionOutcome.Succeeded:
                    LogDistributionSucceeded(logger, input.Target.Id, result.Duration.TotalMilliseconds);
                    break;
                case DistributionOutcome.Failed:
                    LogDistributionFailed(logger, input.Target.Id, result.Error ?? "(no detail)");
                    break;
            }
        }
        catch (Exception ex)
        {
            LogDistributionThrew(logger, ex, input.Target.Id);
            result = DistributionResult.Failure(input.Target, input.StartedAtUtc, ex.Message);
        }

        // Persist LastOutcome so the UI reflects reality between polls — InProgress is a genuine
        // interim state here (the orchestration itself is dehydrated while waiting on the timer),
        // unlike DistributeToTarget's "Running" marker, which only ever covers this activity's own
        // brief execution.
        await TryPersistLastRunAsync(input.Target, result.Outcome, result.CompletedAtUtc, result.Error);

        await PublishDistributionEventAsync(input.Context, input.Target, result);

        return result;
    }

    /// <summary>
    /// Writes a target's last-run status back to the registry, best-effort: a failure here must
    /// never abort or fail the distribution attempt itself, which has already happened either way.
    /// </summary>
    /// <remarks>
    /// A 404 is the expected, benign case of the target having been deleted while this
    /// orchestration was in flight — the registry deliberately refuses to re-create a deleted row
    /// (see TableStorageDistributionTargetRegistry.UpdateAsync), so it gets its own informational
    /// log line rather than being reported as a persistence failure.
    /// </remarks>
    private async Task TryPersistLastRunAsync(DistributionTarget target, DistributionOutcome outcome, DateTimeOffset completedAtUtc, string? error)
    {
        try
        {
            await registry.UpdateAsync(target.WithLastRun(outcome, completedAtUtc, error));
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            LogStatusPersistSkippedTargetGone(logger, target.Id);
        }
        catch (Exception ex)
        {
            LogStatusPersistFailed(logger, ex, target.Id);
        }
    }

    /// <summary>
    /// Publishes a compliance event for a finished distribution attempt. Skips
    /// <see cref="DistributionOutcome.InProgress"/> — it isn't a terminal outcome (the eventual
    /// <see cref="CheckDistributionStatus"/> poll that actually finishes will publish the real one),
    /// and publishing it here would skew the "lagging targets" Workbook panel's average duration
    /// with an elapsed-so-far value rather than a completed one.
    /// </summary>
    private Task PublishDistributionEventAsync(DistributionContext context, DistributionTarget target, DistributionResult result)
    {
        if (result.Outcome == DistributionOutcome.InProgress)
        {
            return Task.CompletedTask;
        }

        return complianceReportingService.PublishAsync(new ComplianceEvent
        {
            TimeGenerated = result.CompletedAtUtc,
            EventType = "DistributionAttempt",
            ResourceType = "Certificate",
            ResourceName = context.CertificateName,
            TargetId = target.Id,
            TargetType = target.TargetType,
            Outcome = result.Outcome.ToString(),
            DurationMs = result.Duration.TotalMilliseconds,
            ErrorMessage = result.Error,
            CorrelationId = context.CorrelationId
        });
    }
}
