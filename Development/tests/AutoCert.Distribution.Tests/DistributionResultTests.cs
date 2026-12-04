using Xunit;

namespace AutoCert.Distribution.Tests;

public sealed class DistributionResultTests
{
    private static DistributionTarget CreateTarget(string type = WellKnownTargetTypes.Null) => new()
    {
        Id = "target-id",
        CertificateName = "example-com",
        TargetType = type
    };

    [Fact]
    public void Success_SetsSucceededOutcomeAndPropagatesTargetFields()
    {
        var target = CreateTarget();
        var startedAt = DateTimeOffset.UtcNow.AddSeconds(-1);

        var result = DistributionResult.Success(target, startedAt);

        Assert.Equal("target-id", result.TargetId);
        Assert.Equal(WellKnownTargetTypes.Null, result.TargetType);
        Assert.Equal(DistributionOutcome.Succeeded, result.Outcome);
        Assert.Null(result.Error);
        Assert.Empty(result.Steps);
        Assert.Equal(startedAt, result.StartedAtUtc);
        Assert.True(result.CompletedAtUtc >= startedAt);
        Assert.True(result.Duration >= TimeSpan.Zero);
    }

    [Fact]
    public void Skip_RecordsReasonAsStepDetail()
    {
        var target = CreateTarget();
        var result = DistributionResult.Skip(target, DateTimeOffset.UtcNow, "already current");

        Assert.Equal(DistributionOutcome.Skipped, result.Outcome);
        var step = Assert.Single(result.Steps);
        Assert.Equal("skip", step.Name);
        Assert.Equal(DistributionOutcome.Skipped, step.Outcome);
        Assert.Equal("already current", step.Detail);
    }

    [Fact]
    public void Failure_SetsErrorAndCarriesProvidedSteps()
    {
        var target = CreateTarget();
        var steps = new[] { new DistributionStep("resolve", DistributionOutcome.Succeeded), new DistributionStep("apply", DistributionOutcome.Failed, "denied") };

        var result = DistributionResult.Failure(target, DateTimeOffset.UtcNow, "AAD token rejected", steps);

        Assert.Equal(DistributionOutcome.Failed, result.Outcome);
        Assert.Equal("AAD token rejected", result.Error);
        Assert.Equal(2, result.Steps.Count);
    }
}
