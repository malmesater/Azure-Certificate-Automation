using System.Text.Json.Serialization;

namespace AutoCert.Distribution;

/// <summary>Outcome classification for a single distribution attempt.</summary>
/// <remarks>
/// Decorated with <see cref="JsonStringEnumConverter"/> directly on the type rather than relying
/// on a global <c>JsonSerializerOptions</c> converter registration — this guarantees string
/// serialization ("Succeeded"/"Skipped"/"Failed") no matter which options instance the HTTP
/// pipeline ends up using to serialize <see cref="DistributionTarget.LastOutcome"/>. A prior fix
/// registered <c>JsonStringEnumConverter</c> globally in Program.cs, which turned out not to be
/// the options instance actually used to serialize API responses.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DistributionOutcome
{
    /// <summary>The distributor completed successfully.</summary>
    Succeeded,

    /// <summary>The distributor determined no action was required (target already up-to-date).</summary>
    Skipped,

    /// <summary>The distributor failed. See <see cref="DistributionResult.Error"/> for details.</summary>
    Failed,

    /// <summary>
    /// A distribution attempt is currently in flight for this target. Written by
    /// <c>DistributionActivities.DistributeToTarget</c> right before it calls the distributor, so
    /// the target's row reflects reality (and drops any stale <c>LastError</c>) for the whole
    /// duration of the attempt rather than only once it finishes. Never persisted as a final
    /// outcome — it is always immediately followed by <see cref="Succeeded"/>, <see cref="Skipped"/>,
    /// <see cref="Failed"/>, or <see cref="InProgress"/>.
    /// </summary>
    Running,

    /// <summary>
    /// The distributor started a long-running Azure operation (e.g. an API Management
    /// <c>hostnameConfigurations</c> update, which can take up to ~80 minutes) and is not waiting
    /// on it synchronously — <see cref="DistributionResult.ResumeToken"/> carries what
    /// <c>ICertificateDistributor.CheckStatusAsync</c> needs to resume polling it later.
    /// <c>CertificateDistributionOrchestrator</c> re-checks via a durable timer (no worker held in
    /// the meantime) instead of blocking an Activity function for the operation's full duration.
    /// Unlike <see cref="Running"/>, this <i>is</i> a real interim <c>LastOutcome</c> — the
    /// orchestration itself is dehydrated between checks, so nothing is actively "running".
    /// </summary>
    InProgress
}

/// <summary>Single step of a distribution, captured for diagnostic reporting.</summary>
public sealed record DistributionStep(string Name, DistributionOutcome Outcome, string? Detail = null);

/// <summary>
/// Result of one <see cref="ICertificateDistributor.DistributeAsync"/> invocation.
/// </summary>
public sealed class DistributionResult
{
    /// <summary>Id of the target registration this result applies to.</summary>
    public required string TargetId { get; init; }

    /// <summary>Target type of the registration (mirrors <see cref="DistributionTarget.TargetType"/>).</summary>
    public required string TargetType { get; init; }

    /// <summary>Overall outcome.</summary>
    public required DistributionOutcome Outcome { get; init; }

    /// <summary>Steps executed during the distribution, in order.</summary>
    public IReadOnlyList<DistributionStep> Steps { get; init; } = [];

    /// <summary>Human-readable error message when <see cref="Outcome"/> is <see cref="DistributionOutcome.Failed"/>.</summary>
    public string? Error { get; init; }

    /// <summary>
    /// Opaque, distributor-specific token needed to resume polling a long-running Azure operation.
    /// Only set when <see cref="Outcome"/> is <see cref="DistributionOutcome.InProgress"/>; passed
    /// back into <c>ICertificateDistributor.CheckStatusAsync</c> on the next check.
    /// </summary>
    public string? ResumeToken { get; init; }

    /// <summary>UTC start time of the attempt.</summary>
    public required DateTimeOffset StartedAtUtc { get; init; }

    /// <summary>UTC end time of the attempt.</summary>
    public required DateTimeOffset CompletedAtUtc { get; init; }

    /// <summary>Elapsed duration of the attempt.</summary>
    public TimeSpan Duration => CompletedAtUtc - StartedAtUtc;

    /// <summary>Convenience factory for a successful result.</summary>
    public static DistributionResult Success(DistributionTarget target, DateTimeOffset startedAtUtc, IReadOnlyList<DistributionStep>? steps = null) => new()
    {
        TargetId = target.Id,
        TargetType = target.TargetType,
        Outcome = DistributionOutcome.Succeeded,
        Steps = steps ?? [],
        StartedAtUtc = startedAtUtc,
        CompletedAtUtc = DateTimeOffset.UtcNow
    };

    /// <summary>Convenience factory for a skipped result.</summary>
    public static DistributionResult Skip(DistributionTarget target, DateTimeOffset startedAtUtc, string reason) => new()
    {
        TargetId = target.Id,
        TargetType = target.TargetType,
        Outcome = DistributionOutcome.Skipped,
        Steps = [new DistributionStep("skip", DistributionOutcome.Skipped, reason)],
        StartedAtUtc = startedAtUtc,
        CompletedAtUtc = DateTimeOffset.UtcNow
    };

    /// <summary>Convenience factory for a still-in-progress result — see <see cref="DistributionOutcome.InProgress"/>.</summary>
    public static DistributionResult Waiting(DistributionTarget target, DateTimeOffset startedAtUtc, string resumeToken, IReadOnlyList<DistributionStep>? steps = null) => new()
    {
        TargetId = target.Id,
        TargetType = target.TargetType,
        Outcome = DistributionOutcome.InProgress,
        Steps = steps ?? [],
        ResumeToken = resumeToken,
        StartedAtUtc = startedAtUtc,
        CompletedAtUtc = DateTimeOffset.UtcNow
    };

    /// <summary>Convenience factory for a failed result.</summary>
    public static DistributionResult Failure(DistributionTarget target, DateTimeOffset startedAtUtc, string error, IReadOnlyList<DistributionStep>? steps = null) => new()
    {
        TargetId = target.Id,
        TargetType = target.TargetType,
        Outcome = DistributionOutcome.Failed,
        Steps = steps ?? [],
        Error = error,
        StartedAtUtc = startedAtUtc,
        CompletedAtUtc = DateTimeOffset.UtcNow
    };
}
