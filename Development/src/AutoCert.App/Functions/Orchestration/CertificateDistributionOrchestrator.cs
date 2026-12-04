using AutoCert.App.Models;
using AutoCert.Distribution;

using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Orchestration;

/// <summary>
/// Fans out one <see cref="DistributionActivities.DistributeToTarget"/> activity per
/// registered target for the given certificate. Waits for all activities and aggregates
/// their <see cref="DistributionResult"/>s.
/// </summary>
public partial class CertificateDistributionOrchestrator
{
    [Function(nameof(DistributeCertificate))]
    public async Task<IReadOnlyList<DistributionResult>> DistributeCertificate(
        [OrchestrationTrigger] TaskOrchestrationContext context,
        DistributeCertificateInput input)
    {
        var logger = context.CreateReplaySafeLogger<CertificateDistributionOrchestrator>();

        // 1. Build the full runtime context (touches Key Vault).
        var distributionContext = await context.CallActivityAsync<DistributionContext>(
            nameof(DistributionActivities.BuildDistributionContext),
            new BuildDistributionContextInput(input.CertificateName, context.InstanceId, input.VaultName));

        // 2. Enumerate enabled targets — keyed off the vault BuildDistributionContext actually
        // resolved (never null, unlike input.VaultName), so a null/omitted input still fans out
        // against the correct (home) vault's registrations.
        var targets = await context.CallActivityAsync<IReadOnlyList<DistributionTarget>>(
            nameof(DistributionActivities.GetEnabledTargets),
            new VaultCertificateRef(distributionContext.VaultName, input.CertificateName));

        if (targets.Count == 0)
        {
            LogNoTargets(logger, input.CertificateName);
            return [];
        }

        LogFanOut(logger, input.CertificateName, targets.Count);

        // 3. Fan-out per resource — DistributeAndWaitAsync below covers both the common case (one
        // activity call, terminal result) and a distributor that starts a long-running Azure
        // operation and returns DistributionOutcome.InProgress instead of blocking on it. Targets
        // that point at the SAME resource (two services on one machine, or a duplicate) run one
        // after the other: they all read-modify-write the same Azure object (a VM's Key Vault
        // extension, a gateway's certificate list), so running them concurrently makes one fail
        // with a conflict or silently overwrite the other's change.
        var tasks = targets
            .GroupBy(ResourceKey)
            .Select(group => DistributeResourceTargetsAsync(context, logger, distributionContext, group.ToList(), _retryPolicy))
            .ToList();
        var results = (await Task.WhenAll(tasks)).SelectMany(groupResults => groupResults).ToList();

        var succeeded = results.Count(r => r.Outcome == DistributionOutcome.Succeeded);
        var skipped = results.Count(r => r.Outcome == DistributionOutcome.Skipped);
        var failed = results.Count(r => r.Outcome == DistributionOutcome.Failed);

        LogFanInSummary(logger, input.CertificateName, succeeded, skipped, failed);

        await NotifyAutomationOutcomesAsync(context, logger, input.CertificateName, targets, results);

        return results;
    }

    /// <summary>
    /// Tells the notification channels how each automation went: a failure opens a ticket and
    /// notifies, a success (or "nothing to do") closes the ticket an earlier failure opened. Never
    /// throws — a broken notification channel must not change the distribution's own result.
    /// </summary>
    private static async Task NotifyAutomationOutcomesAsync(
        TaskOrchestrationContext context,
        ILogger logger,
        string certificateName,
        IReadOnlyList<DistributionTarget> targets,
        IReadOnlyList<DistributionResult> results)
    {
        var notifications = new List<Task>();

        foreach (var result in results)
        {
            var target = targets.FirstOrDefault(candidate => candidate.Id == result.TargetId);

            if (target is null)
            {
                continue;
            }

            var targetName = string.IsNullOrWhiteSpace(target.ResourceName) ? target.Id : target.ResourceName;

            switch (result.Outcome)
            {
                case DistributionOutcome.Failed:
                    notifications.Add(context.CallActivityAsync(
                        nameof(WebhookActivities.SendAutomationFailedEvent),
                        new AutomationNotificationInput(certificateName, target.Id, target.TargetType, targetName, Truncate(result.Error, MaxNotificationErrorLength))));
                    break;

                case DistributionOutcome.Succeeded or DistributionOutcome.Skipped:
                    notifications.Add(context.CallActivityAsync(
                        nameof(WebhookActivities.SendAutomationRecovered),
                        new AutomationNotificationInput(certificateName, target.Id, target.TargetType, targetName)));
                    break;
            }
        }

        try
        {
            await Task.WhenAll(notifications);
        }
        catch (Exception ex)
        {
            LogAutomationNotificationFailed(logger, ex, certificateName);
        }
    }

    // A distributor's error can carry a whole ARM/JSON response body; a ticket or chat message
    // needs the gist, not all of it.
    private const int MaxNotificationErrorLength = 800;

    private static string? Truncate(string? value, int maxLength) =>
        value is { } text && text.Length > maxLength ? string.Concat(text.AsSpan(0, maxLength), "…") : value;

    /// <summary>Identifies the Azure resource a target updates — targets with the same key must not run concurrently.</summary>
    private static string ResourceKey(DistributionTarget target)
        => $"{target.SubscriptionId}|{target.ResourceGroup}|{target.ResourceName}".ToLowerInvariant();

    private static async Task<IReadOnlyList<DistributionResult>> DistributeResourceTargetsAsync(
        TaskOrchestrationContext context,
        ILogger logger,
        DistributionContext distributionContext,
        IReadOnlyList<DistributionTarget> resourceTargets,
        RetryPolicy retryPolicy)
    {
        var results = new List<DistributionResult>(resourceTargets.Count);

        foreach (var target in resourceTargets)
        {
            results.Add(await DistributeWithRetryAsync(context, logger, distributionContext, target, retryPolicy));
        }

        return results;
    }

    /// <summary>
    /// Runs a target to a terminal outcome and, when that outcome is a failure that usually clears
    /// by itself (Azure answering 409 "still processing", 429, 503, …), waits and tries again a
    /// couple of times before giving up. Only the final outcome reaches the notification channels,
    /// so a conflict that sorts itself out does not open a ticket.
    /// </summary>
    private static async Task<DistributionResult> DistributeWithRetryAsync(
        TaskOrchestrationContext context,
        ILogger logger,
        DistributionContext distributionContext,
        DistributionTarget target,
        RetryPolicy retryPolicy)
    {
        var result = await DistributeAndWaitAsync(context, distributionContext, target, retryPolicy);

        foreach (var delay in s_transientRetryDelays)
        {
            if (result.Outcome != DistributionOutcome.Failed || !IsTransientFailure(result.Error))
            {
                break;
            }

            LogTransientRetry(logger, target.Id, delay, result.Error ?? string.Empty);

            await context.CreateTimer(context.CurrentUtcDateTime.Add(delay), CancellationToken.None);

            result = await DistributeAndWaitAsync(context, distributionContext, target, retryPolicy);
        }

        return result;
    }

    /// <summary>
    /// True for failures that say "not right now" rather than "no": a resource busy with an earlier
    /// operation (409, such as the Arc Key Vault extension still installing), throttling (429) and a
    /// temporarily unavailable service (503/504). A distributor reports these as text, so it is the
    /// text that is matched.
    /// </summary>
    internal static bool IsTransientFailure(string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            return false;
        }

        return s_transientMarkers.Any(marker => error.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] s_transientMarkers =
    [
        "Status: 409",
        "(Conflict)",
        "HCRP409",
        "still processing",
        "Status: 429",
        "(Too Many Requests)",
        "Status: 503",
        "(Service Unavailable)",
        "Status: 504",
        "(Gateway Timeout)"
    ];

    // Waits between the retries. Long enough for a busy Arc extension to finish; the first retry
    // comes after two minutes, the second after five.
    private static readonly TimeSpan[] s_transientRetryDelays = [TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5)];

    /// <summary>
    /// Runs one target's <see cref="DistributionActivities.DistributeToTarget"/> attempt to a
    /// terminal outcome. Most targets finish on the first call; a distributor that starts a
    /// long-running Azure operation (e.g. <see cref="AzureApiManagementDistributor"/>) instead
    /// returns <see cref="DistributionOutcome.InProgress"/>, in which case this polls
    /// <see cref="DistributionActivities.CheckDistributionStatus"/> on a durable timer —
    /// <see cref="TaskOrchestrationContext.CreateTimer(TimeSpan, CancellationToken)"/> holds no worker while waiting, unlike
    /// blocking the activity itself for the operation's full duration would.
    /// </summary>
    private static async Task<DistributionResult> DistributeAndWaitAsync(
        TaskOrchestrationContext context,
        DistributionContext distributionContext,
        DistributionTarget target,
        RetryPolicy retryPolicy)
    {
        var result = await context.CallActivityAsync<DistributionResult>(
            nameof(DistributionActivities.DistributeToTarget),
            new DistributeToTargetInput(distributionContext, target),
            TaskOptions.FromRetryPolicy(retryPolicy));

        if (result.Outcome != DistributionOutcome.InProgress)
        {
            return result;
        }

        // Computed once from the original attempt's start time and reused unchanged on every
        // poll — CheckDistributionStatus is the one that compares it against DateTimeOffset.UtcNow
        // and gives up (as a Failed result) once past it, so this loop always terminates even if
        // the underlying Azure operation never does.
        var deadlineUtc = result.StartedAtUtc.Add(s_longRunningMaxWait);

        while (result.Outcome == DistributionOutcome.InProgress)
        {
            await context.CreateTimer(context.CurrentUtcDateTime.Add(s_longRunningPollInterval), CancellationToken.None);

            result = await context.CallActivityAsync<DistributionResult>(
                nameof(DistributionActivities.CheckDistributionStatus),
                new CheckDistributionStatusInput(distributionContext, target, result.ResumeToken!, result.StartedAtUtc, deadlineUtc),
                TaskOptions.FromRetryPolicy(retryPolicy));
        }

        return result;
    }

    /// <summary>Returns the deterministic sub-orchestration id used when launching from issuance.</summary>
    public static string GetSubInstanceId(string parentInstanceId, string certificateName)
        => $"distribution-{parentInstanceId}-{certificateName}";

    // Retry per target activity. Idempotent distributors handle re-runs gracefully.
    private readonly RetryPolicy _retryPolicy = new(
        maxNumberOfAttempts: 3,
        firstRetryInterval: TimeSpan.FromSeconds(10),
        backoffCoefficient: 2.0);

    // How often to re-check a distributor-started long-running Azure operation (e.g. API
    // Management's hostnameConfigurations PATCH, observed up to ~80 minutes) and how long to keep
    // doing so before giving up. Both live here — not in the distributor — because "how long is
    // too long to wait" is orchestration policy, not something specific to any one Azure resource
    // type.
    private static readonly TimeSpan s_longRunningPollInterval = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan s_longRunningMaxWait = TimeSpan.FromHours(6);

    [LoggerMessage(LogLevel.Information, "No enabled distribution targets found. CertificateName: {CertificateName}")]
    private static partial void LogNoTargets(ILogger logger, string certificateName);

    [LoggerMessage(LogLevel.Information, "Distribution fan-out started. CertificateName: {CertificateName}. TargetCount: {TargetCount}")]
    private static partial void LogFanOut(ILogger logger, string certificateName, int targetCount);

    [LoggerMessage(LogLevel.Warning, "Distribution failed with an error that usually clears by itself; trying again. TargetId: {TargetId}. WaitingFor: {Delay}. Error: {Error}")]
    private static partial void LogTransientRetry(ILogger logger, string targetId, TimeSpan delay, string error);

    [LoggerMessage(LogLevel.Warning, "Sending the automation notifications threw an exception and was ignored. CertificateName: {CertificateName}")]
    private static partial void LogAutomationNotificationFailed(ILogger logger, Exception exception, string certificateName);

    [LoggerMessage(LogLevel.Information, "Distribution fan-in completed. CertificateName: {CertificateName}. Succeeded: {Succeeded}. Skipped: {Skipped}. Failed: {Failed}")]
    private static partial void LogFanInSummary(ILogger logger, string certificateName, int succeeded, int skipped, int failed);
}

/// <summary>Input for <see cref="CertificateDistributionOrchestrator.DistributeCertificate"/>. VaultName null means "use the home vault" — see BuildDistributionContextInput.</summary>
public sealed record DistributeCertificateInput(string CertificateName, string? VaultName = null);
