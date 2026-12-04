using Xunit;

namespace AutoCert.Distribution.Tests;

public sealed class WindowsServicesTests
{
    [Fact]
    public void ResolveServices_UnifiedTypeWithExplicitServices_ReturnsBoth()
    {
        var target = CreateTarget(WellKnownTargetTypes.AzureVmWindows, services: "[\"iis\",\"apache2\"]");

        var services = WindowsServices.ResolveServices(target);

        Assert.Equal(["iis", "apache2"], services);
    }

    [Fact]
    public void ResolveServices_UnifiedTypeWithoutServicesParameter_ReturnsEmpty()
    {
        var target = CreateTarget(WellKnownTargetTypes.ArcWindows);

        Assert.Empty(WindowsServices.ResolveServices(target));
    }

    // The legacy Windows types are not equivalent to the Linux ones: an *.windows.iis row only ever
    // ran a runCommand when a site name was configured, and a blank one meant "this machine doesn't
    // run IIS" rather than "use the default site". Inferring "iis" purely from the type string would
    // start issuing rebinds against machines that have deliberately never had one.
    [Theory]
    [InlineData(WellKnownTargetTypes.ArcWindowsIis)]
    [InlineData(WellKnownTargetTypes.AzureVmWindowsIis)]
    public void ResolveServices_LegacyTypeWithSiteName_ImpliesIis(string legacyTargetType)
    {
        var target = CreateTarget(legacyTargetType, siteName: "Default Web Site");

        Assert.Equal(["iis"], WindowsServices.ResolveServices(target));
    }

    [Theory]
    [InlineData(WellKnownTargetTypes.ArcWindowsIis)]
    [InlineData(WellKnownTargetTypes.AzureVmWindowsIis)]
    public void ResolveServices_LegacyTypeWithoutSiteName_ReturnsEmpty(string legacyTargetType)
    {
        var target = CreateTarget(legacyTargetType);

        Assert.Empty(WindowsServices.ResolveServices(target));
    }

    // This is what lets an existing IIS target gain Apache without being deleted and recreated.
    [Fact]
    public void ResolveServices_LegacyTypeWithExplicitServices_PrefersTheParameter()
    {
        var target = CreateTarget(WellKnownTargetTypes.AzureVmWindowsIis, services: "[\"iis\",\"apache2\"]", siteName: "Default Web Site");

        Assert.Equal(["iis", "apache2"], WindowsServices.ResolveServices(target));
    }

    [Fact]
    public void ResolveServices_MalformedServicesJson_FallsBackToLegacyInference()
    {
        var target = CreateTarget(WellKnownTargetTypes.AzureVmWindowsIis, services: "not-json", siteName: "Default Web Site");

        Assert.Equal(["iis"], WindowsServices.ResolveServices(target));
    }

    [Fact]
    public void ResolveServices_DeduplicatesAndLowercases()
    {
        var target = CreateTarget(WellKnownTargetTypes.AzureVmWindows, services: "[\"IIS\",\"iis\",\"Apache2\"]");

        Assert.Equal(["iis", "apache2"], WindowsServices.ResolveServices(target));
    }

    [Fact]
    public void ResolveServices_RdGateway_IsKnownAndResolved()
    {
        var target = CreateTarget(WellKnownTargetTypes.ArcWindows, services: "[\"RDGateway\",\"iis\"]");

        Assert.Contains("rdgateway", WindowsServices.KnownServices);
        Assert.Equal(["rdgateway", "iis"], WindowsServices.ResolveServices(target));
    }

    [Fact]
    public void ResolveServices_RdsDeployment_IsKnownAndResolved()
    {
        var target = CreateTarget(WellKnownTargetTypes.ArcWindows, services: "[\"RDSDeployment\"]");

        Assert.Contains("rdsdeployment", WindowsServices.KnownServices);
        Assert.Equal(["rdsdeployment"], WindowsServices.ResolveServices(target));
    }

    [Fact]
    public void ResolveApacheDefaults_WithNoParameters_ArePerCertificateAndStable()
    {
        var target = CreateTarget(WellKnownTargetTypes.AzureVmWindows, services: "[\"apache2\"]");

        Assert.Equal(WindowsServices.DefaultApacheServiceName, WindowsServices.ResolveApacheServiceName(target));
        Assert.Equal("C:\\ProgramData\\AutoCert\\apache2\\example-com\\fullchain.pem", WindowsServices.ResolveApacheCertPath(target));
        Assert.Equal("C:\\ProgramData\\AutoCert\\apache2\\example-com\\privkey.pem", WindowsServices.ResolveApacheKeyPath(target));
    }

    [Fact]
    public void ResolveApacheDefaults_WithParameters_AreOverridden()
    {
        var target = CreateTarget(
            WellKnownTargetTypes.AzureVmWindows,
            services: "[\"apache2\"]",
            extraParameters: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [WindowsServices.ApacheServiceNameParameter] = "Apache2.4-prod",
                [WindowsServices.ApacheCertPathParameter] = "C:\\Apache24\\conf\\ssl\\chain.pem",
                [WindowsServices.ApacheKeyPathParameter] = "C:\\Apache24\\conf\\ssl\\key.pem"
            });

        Assert.Equal("Apache2.4-prod", WindowsServices.ResolveApacheServiceName(target));
        Assert.Equal("C:\\Apache24\\conf\\ssl\\chain.pem", WindowsServices.ResolveApacheCertPath(target));
        Assert.Equal("C:\\Apache24\\conf\\ssl\\key.pem", WindowsServices.ResolveApacheKeyPath(target));
    }

    private static DistributionTarget CreateTarget(
        string targetType,
        string? services = null,
        string? siteName = null,
        IReadOnlyDictionary<string, string>? extraParameters = null)
    {
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (services is not null)
        {
            parameters[WindowsServices.ServicesParameter] = services;
        }

        if (siteName is not null)
        {
            parameters[WindowsServices.SiteNameParameter] = siteName;
        }

        foreach (var (key, value) in extraParameters ?? new Dictionary<string, string>())
        {
            parameters[key] = value;
        }

        return new DistributionTarget
        {
            Id = "id-1",
            CertificateName = "example-com",
            TargetType = targetType,
            ResourceGroup = "rg-servers",
            ResourceName = "web01",
            Parameters = parameters
        };
    }
}
