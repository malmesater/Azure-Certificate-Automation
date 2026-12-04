using Xunit;

namespace AutoCert.Distribution.Tests;

public sealed class NullDistributorTests
{
    private static DistributionContext CreateContext() => new()
    {
        CertificateName = "example-com",
        VaultName = "kv-example",
        KeyVaultUri = new Uri("https://kv-example.vault.azure.net/"),
        KeyVaultCertificateId = new Uri("https://kv-example.vault.azure.net/certificates/example-com/abc123"),
        KeyVaultSecretId = new Uri("https://kv-example.vault.azure.net/secrets/example-com/abc123"),
        CertificateVersion = "abc123",
        Thumbprint = "0123456789ABCDEF0123456789ABCDEF01234567",
        NotBeforeUtc = DateTimeOffset.UtcNow,
        NotAfterUtc = DateTimeOffset.UtcNow.AddDays(90),
        DnsNames = ["example.com", "www.example.com"],
        CorrelationId = "orch-42"
    };

    private static DistributionTarget CreateTarget(string type = WellKnownTargetTypes.Null) => new()
    {
        Id = "target-null",
        CertificateName = "example-com",
        TargetType = type
    };

    [Fact]
    public void CanHandle_IsTrueForNullTargetType_IgnoringCase()
    {
        var distributor = new NullDistributor();

        Assert.True(distributor.CanHandle(CreateTarget(WellKnownTargetTypes.Null)));
        Assert.True(distributor.CanHandle(CreateTarget("NULL")));
    }

    [Fact]
    public void CanHandle_IsFalseForOtherTargetTypes()
    {
        var distributor = new NullDistributor();

        Assert.False(distributor.CanHandle(CreateTarget(WellKnownTargetTypes.AzureAppService)));
        Assert.False(distributor.CanHandle(CreateTarget(WellKnownTargetTypes.ArcLinuxNginx)));
    }

    [Fact]
    public async Task DistributeAsync_ReturnsSuccessAndCapturesCertificateNameInDetail()
    {
        var distributor = new NullDistributor();

        var result = await distributor.DistributeAsync(CreateContext(), CreateTarget(), TestContext.Current.CancellationToken);

        Assert.Equal(DistributionOutcome.Succeeded, result.Outcome);
        Assert.Equal(WellKnownTargetTypes.Null, result.TargetType);
        Assert.Equal("target-null", result.TargetId);
        Assert.Null(result.Error);
        var step = Assert.Single(result.Steps);
        Assert.Equal("null.distribute", step.Name);
        Assert.Equal(DistributionOutcome.Succeeded, step.Outcome);
        Assert.NotNull(step.Detail);
        Assert.Contains("example-com", step.Detail!);
        Assert.Contains("abc123", step.Detail);
    }

    [Fact]
    public async Task DistributeAsync_RejectsNullContext()
    {
        var distributor = new NullDistributor();

        await Assert.ThrowsAsync<ArgumentNullException>(() => distributor.DistributeAsync(null!, CreateTarget(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DistributeAsync_RejectsNullTarget()
    {
        var distributor = new NullDistributor();

        await Assert.ThrowsAsync<ArgumentNullException>(() => distributor.DistributeAsync(CreateContext(), null!, TestContext.Current.CancellationToken));
    }
}
