using Xunit;

namespace AutoCert.Distribution.Tests;

public sealed class DistributionTargetTests
{
    [Fact]
    public void Defaults_ProduceEmptyDictionariesAndEnabledTrue()
    {
        var target = new DistributionTarget
        {
            Id = "id-1",
            CertificateName = "example-com",
            TargetType = WellKnownTargetTypes.Null
        };

        Assert.Empty(target.Parameters);
        Assert.Empty(target.Tags);
        Assert.Equal(string.Empty, target.SubscriptionId);
        Assert.Equal(string.Empty, target.ResourceGroup);
        Assert.Equal(string.Empty, target.ResourceName);
        Assert.True(target.Enabled);
    }

    [Fact]
    public void Parameters_LookupIsCaseInsensitive()
    {
        var target = new DistributionTarget
        {
            Id = "id-1",
            CertificateName = "example-com",
            TargetType = WellKnownTargetTypes.AzureAppService,
            Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["hostName"] = "example.com"
            }
        };

        Assert.Equal("example.com", target.Parameters["HOSTNAME"]);
        Assert.True(target.Parameters.ContainsKey("HostName"));
    }

    [Fact]
    public void WithLastRun_SetsStatusFields_PreservesEverythingElse_LeavesUpdatedAtUtcUntouched()
    {
        var createdAt = DateTimeOffset.UtcNow.AddDays(-1);
        var updatedAt = DateTimeOffset.UtcNow.AddHours(-1);

        var target = new DistributionTarget
        {
            Id = "id-1",
            CertificateName = "example-com",
            TargetType = WellKnownTargetTypes.AzureAppService,
            SubscriptionId = "sub-1",
            ResourceGroup = "rg-1",
            ResourceName = "site-1",
            Parameters = new Dictionary<string, string> { ["a"] = "b" },
            Tags = new Dictionary<string, string> { ["c"] = "d" },
            Enabled = true,
            CreatedAtUtc = createdAt,
            UpdatedAtUtc = updatedAt
        };

        var ranAt = DateTimeOffset.UtcNow;
        var updated = target.WithLastRun(DistributionOutcome.Failed, ranAt, "boom");

        Assert.Equal(target.Id, updated.Id);
        Assert.Equal(target.CertificateName, updated.CertificateName);
        Assert.Equal(target.TargetType, updated.TargetType);
        Assert.Equal(target.SubscriptionId, updated.SubscriptionId);
        Assert.Equal(target.ResourceGroup, updated.ResourceGroup);
        Assert.Equal(target.ResourceName, updated.ResourceName);
        Assert.Same(target.Parameters, updated.Parameters);
        Assert.Same(target.Tags, updated.Tags);
        Assert.Equal(target.Enabled, updated.Enabled);
        Assert.Equal(createdAt, updated.CreatedAtUtc);
        Assert.Equal(updatedAt, updated.UpdatedAtUtc); // deliberately untouched by a distribution run

        Assert.Equal(DistributionOutcome.Failed, updated.LastOutcome);
        Assert.Equal(ranAt, updated.LastRunUtc);
        Assert.Equal("boom", updated.LastError);
    }
}
