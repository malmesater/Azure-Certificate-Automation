namespace AutoCert.Distribution;

/// <summary>
/// Distributor that only logs. Handles targets of type <see cref="WellKnownTargetTypes.Null"/>
/// and always returns <see cref="DistributionOutcome.Succeeded"/>.
///
/// Its purpose is to prove the end-to-end wiring — Key Vault renewal → issuance
/// orchestrator → distribution orchestrator → per-target activity — without touching a real
/// resource. Keep this in production DI; it is invaluable when triaging deployment issues.
/// </summary>
public sealed class NullDistributor : ICertificateDistributor
{
    /// <inheritdoc />
    public bool CanHandle(DistributionTarget target)
        => target is not null
           && string.Equals(target.TargetType, WellKnownTargetTypes.Null, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public Task<DistributionResult> DistributeAsync(
        DistributionContext context,
        DistributionTarget target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(target);

        var startedAt = DateTimeOffset.UtcNow;
        var detail = $"NullDistributor received certificate '{context.CertificateName}' version '{context.CertificateVersion}' for target '{target.Id}'.";

        return Task.FromResult(DistributionResult.Success(
            target,
            startedAt,
            [new DistributionStep("null.distribute", DistributionOutcome.Succeeded, detail)]));
    }
}
