namespace AutoCert.Distribution;

/// <summary>
/// Combines the per-service <see cref="DistributionResult"/>s a multi-service target produces into
/// a single overall result. Shared by <see cref="LinuxServices"/> and <see cref="WindowsServices"/>
/// — a target that reloads several web servers runs one independent <c>runCommand</c> per service,
/// and the caller still has to report one outcome for the target as a whole.
/// </summary>
internal static class ServiceResults
{
    /// <summary>
    /// Aggregates <paramref name="perService"/> into one result:
    /// <see cref="DistributionOutcome.Failed"/> if any service failed — so one bad reload is never
    /// masked by another that happened to succeed — else <see cref="DistributionOutcome.Succeeded"/>
    /// if any succeeded, else <see cref="DistributionOutcome.Skipped"/> (every service reported no
    /// change). Every per-service step is kept, with its <see cref="DistributionStep.Name"/>
    /// prefixed by the service id (e.g. <c>"apache2:run-script"</c>), so the diagnostic step list
    /// still shows exactly what happened to each service.
    /// </summary>
    internal static DistributionResult Aggregate(
        DistributionTarget target,
        DateTimeOffset startedAt,
        IReadOnlyList<(string Service, DistributionResult Result)> perService)
    {
        var steps = new List<DistributionStep>();
        var failedErrors = new List<string>();
        var anyFailed = false;
        var anySucceeded = false;

        foreach (var (service, result) in perService)
        {
            foreach (var step in result.Steps)
            {
                steps.Add(step with { Name = $"{service}:{step.Name}" });
            }

            if (result.Outcome == DistributionOutcome.Failed)
            {
                anyFailed = true;
                failedErrors.Add($"{service}: {result.Error}");
            }
            else if (result.Outcome == DistributionOutcome.Succeeded)
            {
                anySucceeded = true;
            }
        }

        var completedAt = DateTimeOffset.UtcNow;

        if (anyFailed)
        {
            return new DistributionResult
            {
                TargetId = target.Id,
                TargetType = target.TargetType,
                Outcome = DistributionOutcome.Failed,
                Steps = steps,
                Error = string.Join("; ", failedErrors),
                StartedAtUtc = startedAt,
                CompletedAtUtc = completedAt
            };
        }

        return new DistributionResult
        {
            TargetId = target.Id,
            TargetType = target.TargetType,
            Outcome = anySucceeded ? DistributionOutcome.Succeeded : DistributionOutcome.Skipped,
            Steps = steps,
            StartedAtUtc = startedAt,
            CompletedAtUtc = completedAt
        };
    }
}
