namespace AutoCert.Entra;

/// <summary>Single step of a credential rotation, captured for diagnostic reporting.</summary>
public sealed record EntraCredentialStep(string Name, EntraCredentialOutcome Outcome, string? Detail = null);

/// <summary>
/// Which credential-bookkeeping change (if any) an <see cref="EntraCredentialRotationResult"/>
/// represents. A single evaluation performs at most one of these per call — see
/// <see cref="IEntraDirectoryService.EvaluateAndRotateAsync"/>.
/// </summary>
public enum EntraCredentialRotationAction
{
    /// <summary>Nothing was due; no credential was added or removed.</summary>
    None,

    /// <summary>A new credential was added and is now <see cref="EntraCredentialTarget.CurrentKeyId"/>.</summary>
    CredentialAdded,

    /// <summary>The previous credential (<see cref="EntraCredentialTarget.PendingRemovalKeyId"/>) was removed after its grace period elapsed.</summary>
    PendingRemovalCompleted,

    /// <summary>
    /// A single-slot credential (currently only <see cref="EntraCredentialType.AppProxyCertificate"/>) was
    /// atomically replaced by Graph in one PATCH — unlike <see cref="CredentialAdded"/>, there is no
    /// previous credential left behind to track for later removal.
    /// </summary>
    CredentialReplaced
}

/// <summary>Result of one credential rotation evaluation against an <see cref="EntraCredentialTarget"/>.</summary>
public sealed class EntraCredentialRotationResult
{
    /// <summary>Id of the target registration this result applies to.</summary>
    public required string TargetId { get; init; }

    /// <summary>Overall outcome.</summary>
    public required EntraCredentialOutcome Outcome { get; init; }

    /// <summary>Which credential-bookkeeping change this result represents, when <see cref="Outcome"/> is <see cref="EntraCredentialOutcome.Succeeded"/>.</summary>
    public EntraCredentialRotationAction Action { get; init; } = EntraCredentialRotationAction.None;

    /// <summary>Steps executed during the rotation, in order.</summary>
    public IReadOnlyList<EntraCredentialStep> Steps { get; init; } = [];

    /// <summary>Human-readable error message when <see cref="Outcome"/> is <see cref="EntraCredentialOutcome.Failed"/>.</summary>
    public string? Error { get; init; }

    /// <summary>Key id of the newly added credential, when <see cref="Action"/> is <see cref="EntraCredentialRotationAction.CredentialAdded"/>.</summary>
    public string? NewKeyId { get; init; }

    /// <summary>Expiry of the newly added credential, when <see cref="Action"/> is <see cref="EntraCredentialRotationAction.CredentialAdded"/>.</summary>
    public DateTimeOffset? NewExpiresAtUtc { get; init; }

    /// <summary>UTC start time of the attempt.</summary>
    public required DateTimeOffset StartedAtUtc { get; init; }

    /// <summary>UTC end time of the attempt.</summary>
    public required DateTimeOffset CompletedAtUtc { get; init; }

    /// <summary>Convenience factory for a result where a new credential was added.</summary>
    public static EntraCredentialRotationResult CredentialAdded(EntraCredentialTarget target, DateTimeOffset startedAtUtc, string newKeyId, DateTimeOffset newExpiresAtUtc, IReadOnlyList<EntraCredentialStep>? steps = null) => new()
    {
        TargetId = target.Id,
        Outcome = EntraCredentialOutcome.Succeeded,
        Action = EntraCredentialRotationAction.CredentialAdded,
        Steps = steps ?? [],
        NewKeyId = newKeyId,
        NewExpiresAtUtc = newExpiresAtUtc,
        StartedAtUtc = startedAtUtc,
        CompletedAtUtc = DateTimeOffset.UtcNow
    };

    /// <summary>Convenience factory for a result where a single-slot credential was atomically replaced (no pending removal).</summary>
    public static EntraCredentialRotationResult CredentialReplaced(EntraCredentialTarget target, DateTimeOffset startedAtUtc, string newKeyId, DateTimeOffset newExpiresAtUtc, IReadOnlyList<EntraCredentialStep>? steps = null) => new()
    {
        TargetId = target.Id,
        Outcome = EntraCredentialOutcome.Succeeded,
        Action = EntraCredentialRotationAction.CredentialReplaced,
        Steps = steps ?? [],
        NewKeyId = newKeyId,
        NewExpiresAtUtc = newExpiresAtUtc,
        StartedAtUtc = startedAtUtc,
        CompletedAtUtc = DateTimeOffset.UtcNow
    };

    /// <summary>Convenience factory for a result where the pending-removal credential was cleaned up.</summary>
    public static EntraCredentialRotationResult PendingRemovalCompleted(EntraCredentialTarget target, DateTimeOffset startedAtUtc, IReadOnlyList<EntraCredentialStep>? steps = null) => new()
    {
        TargetId = target.Id,
        Outcome = EntraCredentialOutcome.Succeeded,
        Action = EntraCredentialRotationAction.PendingRemovalCompleted,
        Steps = steps ?? [],
        StartedAtUtc = startedAtUtc,
        CompletedAtUtc = DateTimeOffset.UtcNow
    };

    /// <summary>Convenience factory for a skipped result — nothing was due.</summary>
    public static EntraCredentialRotationResult Skip(EntraCredentialTarget target, DateTimeOffset startedAtUtc, string reason) => new()
    {
        TargetId = target.Id,
        Outcome = EntraCredentialOutcome.Skipped,
        Steps = [new EntraCredentialStep("skip", EntraCredentialOutcome.Skipped, reason)],
        StartedAtUtc = startedAtUtc,
        CompletedAtUtc = DateTimeOffset.UtcNow
    };

    /// <summary>Convenience factory for a failed result.</summary>
    public static EntraCredentialRotationResult Failure(EntraCredentialTarget target, DateTimeOffset startedAtUtc, string error, IReadOnlyList<EntraCredentialStep>? steps = null) => new()
    {
        TargetId = target.Id,
        Outcome = EntraCredentialOutcome.Failed,
        Steps = steps ?? [],
        Error = error,
        StartedAtUtc = startedAtUtc,
        CompletedAtUtc = DateTimeOffset.UtcNow
    };
}
