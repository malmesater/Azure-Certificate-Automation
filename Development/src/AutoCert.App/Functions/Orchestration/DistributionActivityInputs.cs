using AutoCert.Distribution;

namespace AutoCert.App.Functions.Orchestration;

/// <summary>Input for <see cref="DistributionActivities.BuildDistributionContext"/>. VaultName null means "use the home vault" — the manual redistribute/add-target endpoints don't yet expose a vault selector.</summary>
public sealed record BuildDistributionContextInput(string CertificateName, string CorrelationId, string? VaultName = null);

/// <summary>Input for <see cref="DistributionActivities.DistributeToTarget"/>.</summary>
public sealed record DistributeToTargetInput(DistributionContext Context, DistributionTarget Target);

/// <summary>Input for <see cref="DistributionActivities.CheckDistributionStatus"/>.</summary>
/// <param name="StartedAtUtc">The original <see cref="DistributionActivities.DistributeToTarget"/> attempt's start time — for accurate <see cref="DistributionResult.Duration"/> reporting, not the deadline.</param>
/// <param name="DeadlineUtc">Computed once by the orchestrator (<c>StartedAtUtc + max wait</c>) and passed unchanged on every poll — how long this target is allowed to stay <see cref="DistributionOutcome.InProgress"/> before being given up on as <see cref="DistributionOutcome.Failed"/>.</param>
public sealed record CheckDistributionStatusInput(DistributionContext Context, DistributionTarget Target, string ResumeToken, DateTimeOffset StartedAtUtc, DateTimeOffset DeadlineUtc);
