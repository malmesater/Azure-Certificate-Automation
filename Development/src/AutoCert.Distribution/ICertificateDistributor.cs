namespace AutoCert.Distribution;

/// <summary>
/// Contract implemented by every certificate distribution strategy (Azure App Service,
/// Azure Arc + Nginx/Apache2/IIS, etc.). Registered in DI; the orchestrator picks the
/// correct distributor per target via <see cref="CanHandle"/>.
/// </summary>
public interface ICertificateDistributor
{
    /// <summary>
    /// Returns <c>true</c> when this distributor is responsible for the given target.
    /// Typically compares <see cref="DistributionTarget.TargetType"/> against a well-known
    /// discriminator (see <see cref="WellKnownTargetTypes"/>) and validates any required
    /// entries in <see cref="DistributionTarget.Parameters"/>.
    /// </summary>
    bool CanHandle(DistributionTarget target);

    /// <summary>
    /// Push the certificate described by <paramref name="context"/> to the target described
    /// by <paramref name="target"/>. Must be idempotent — a re-run against an already
    /// up-to-date target should return <see cref="DistributionOutcome.Skipped"/>. May return
    /// <see cref="DistributionOutcome.InProgress"/> instead of blocking on a long-running Azure
    /// operation — see <see cref="CheckStatusAsync"/>.
    /// </summary>
    Task<DistributionResult> DistributeAsync(
        DistributionContext context,
        DistributionTarget target,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resumes polling a long-running Azure operation previously started by
    /// <see cref="DistributeAsync"/>, using the <see cref="DistributionResult.ResumeToken"/> it
    /// returned alongside <see cref="DistributionOutcome.InProgress"/>. Called by
    /// <c>DistributionActivities.CheckDistributionStatus</c> from a durable-timer poll loop at the
    /// orchestrator level — never blocks for the operation's full duration. Returns
    /// <see cref="DistributionOutcome.Succeeded"/>/<see cref="DistributionOutcome.Failed"/> once the
    /// operation reaches a terminal state, or another <see cref="DistributionOutcome.InProgress"/>
    /// (with a fresh <see cref="DistributionResult.ResumeToken"/>) if it's still running.
    /// </summary>
    /// <remarks>
    /// The default implementation throws <see cref="NotSupportedException"/> — only a distributor
    /// that can actually return <see cref="DistributionOutcome.InProgress"/> from
    /// <see cref="DistributeAsync"/> needs to override this.
    /// </remarks>
    /// <param name="startedAtUtc">
    /// The original attempt's start time (the first <see cref="DistributeAsync"/> call, not this
    /// check) — carried through purely so the returned <see cref="DistributionResult"/> reports an
    /// accurate end-to-end <see cref="DistributionResult.Duration"/>. Not a timeout: how long to
    /// keep polling before giving up is the caller's policy, not this method's.
    /// </param>
    Task<DistributionResult> CheckStatusAsync(
        DistributionContext context,
        DistributionTarget target,
        string resumeToken,
        DateTimeOffset startedAtUtc,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException($"{GetType().Name} never returns {nameof(DistributionOutcome.InProgress)}, so it does not support status polling.");
}
