using Xunit;

namespace AutoCert.Distribution.Tests;

public sealed class LinuxServicesTests
{
    [Fact]
    public void ResolveServices_UnifiedTypeWithExplicitServices_ReturnsBoth()
    {
        var target = CreateTarget(WellKnownTargetTypes.ArcLinux, services: "[\"nginx\",\"apache2\"]");

        var services = LinuxServices.ResolveServices(target);

        Assert.Equal(["nginx", "apache2"], services);
    }

    [Fact]
    public void ResolveServices_UnifiedTypeWithoutServicesParameter_ReturnsEmpty()
    {
        var target = CreateTarget(WellKnownTargetTypes.AzureVmLinux);

        var services = LinuxServices.ResolveServices(target);

        Assert.Empty(services);
    }

    [Theory]
    [InlineData(WellKnownTargetTypes.ArcLinuxNginx, "nginx")]
    [InlineData(WellKnownTargetTypes.ArcLinuxApache2, "apache2")]
    [InlineData(WellKnownTargetTypes.AzureVmLinuxNginx, "nginx")]
    [InlineData(WellKnownTargetTypes.AzureVmLinuxApache2, "apache2")]
    public void ResolveServices_LegacyTypeWithoutServicesParameter_ImpliesSingleService(string legacyTargetType, string expectedService)
    {
        var target = CreateTarget(legacyTargetType);

        var services = LinuxServices.ResolveServices(target);

        Assert.Equal([expectedService], services);
    }

    [Fact]
    public void ResolveServices_LegacyTypeWithExplicitServices_ExplicitParameterWins()
    {
        // Confirms an old arc.linux.nginx row can be edited to add a second service without
        // needing its TargetType to change (which never happens post-registration).
        var target = CreateTarget(WellKnownTargetTypes.ArcLinuxNginx, services: "[\"nginx\",\"apache2\"]");

        var services = LinuxServices.ResolveServices(target);

        Assert.Equal(["nginx", "apache2"], services);
    }

    [Fact]
    public void ResolveServices_MalformedServicesJson_FallsBackToLegacyTypeInference()
    {
        var target = CreateTarget(WellKnownTargetTypes.ArcLinuxNginx, services: "not-json");

        var services = LinuxServices.ResolveServices(target);

        Assert.Equal(["nginx"], services);
    }

    [Fact]
    public void ResolveServices_DuplicateAndBlankEntries_DedupedAndTrimmed()
    {
        var target = CreateTarget(WellKnownTargetTypes.ArcLinux, services: "[\"Nginx\",\" nginx \",\"\",\"apache2\"]");

        var services = LinuxServices.ResolveServices(target);

        Assert.Equal(["nginx", "apache2"], services);
    }

    [Fact]
    public void AggregateServiceResults_AllSucceeded_ReturnsSucceededWithFlattenedSteps()
    {
        var target = CreateTarget(WellKnownTargetTypes.ArcLinux);
        var startedAt = DateTimeOffset.UtcNow;
        var perService = new List<(string Service, DistributionResult Result)>
        {
            ("nginx", DistributionResult.Success(target, startedAt, [new DistributionStep("run-script", DistributionOutcome.Succeeded, "ok")])),
            ("apache2", DistributionResult.Success(target, startedAt, [new DistributionStep("run-script", DistributionOutcome.Succeeded, "ok")]))
        };

        var result = LinuxServices.AggregateServiceResults(target, startedAt, perService);

        Assert.Equal(DistributionOutcome.Succeeded, result.Outcome);
        Assert.Equal(2, result.Steps.Count);
        Assert.Contains(result.Steps, s => s.Name == "nginx:run-script");
        Assert.Contains(result.Steps, s => s.Name == "apache2:run-script");
    }

    [Fact]
    public void AggregateServiceResults_OneFailedOneSucceeded_ReturnsFailedWithBothServiceNamesInError()
    {
        var target = CreateTarget(WellKnownTargetTypes.ArcLinux);
        var startedAt = DateTimeOffset.UtcNow;
        var perService = new List<(string Service, DistributionResult Result)>
        {
            ("nginx", DistributionResult.Success(target, startedAt, [new DistributionStep("run-script", DistributionOutcome.Succeeded, "ok")])),
            ("apache2", DistributionResult.Failure(target, startedAt, "apache2 config invalid"))
        };

        var result = LinuxServices.AggregateServiceResults(target, startedAt, perService);

        Assert.Equal(DistributionOutcome.Failed, result.Outcome);
        Assert.Contains("apache2", result.Error);
        Assert.Contains("apache2 config invalid", result.Error);
    }

    [Fact]
    public void AggregateServiceResults_AllSkipped_ReturnsSkipped()
    {
        var target = CreateTarget(WellKnownTargetTypes.ArcLinux);
        var startedAt = DateTimeOffset.UtcNow;
        var perService = new List<(string Service, DistributionResult Result)>
        {
            ("nginx", DistributionResult.Skip(target, startedAt, "no change")),
            ("apache2", DistributionResult.Skip(target, startedAt, "no change"))
        };

        var result = LinuxServices.AggregateServiceResults(target, startedAt, perService);

        Assert.Equal(DistributionOutcome.Skipped, result.Outcome);
    }

    [Fact]
    public void AggregateServiceResults_EmptyList_ReturnsSkipped()
    {
        var target = CreateTarget(WellKnownTargetTypes.ArcLinux);
        var startedAt = DateTimeOffset.UtcNow;

        var result = LinuxServices.AggregateServiceResults(target, startedAt, []);

        Assert.Equal(DistributionOutcome.Skipped, result.Outcome);
        Assert.Empty(result.Steps);
    }

    private static DistributionTarget CreateTarget(string targetType, string? services = null) => new()
    {
        Id = "id-1",
        CertificateName = "example-com",
        TargetType = targetType,
        ResourceGroup = "rg-servers",
        ResourceName = "web01",
        Parameters = services is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [LinuxServices.ServicesParameter] = services }
    };
}
