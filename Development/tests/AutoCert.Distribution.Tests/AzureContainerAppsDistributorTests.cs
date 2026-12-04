using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace AutoCert.Distribution.Tests;

public sealed class AzureContainerAppsDistributorTests
{
    private static readonly AzureContainerAppsDistributor s_distributor = new(
        armClient: null!,
        secretClient: null!,
        options: Options.Create(new AzureDistributorOptions()),
        dnsProvisioner: null!,
        logger: NullLogger<AzureContainerAppsDistributor>.Instance);

    [Fact]
    public void CanHandle_WrongTargetType_ReturnsFalse()
    {
        var target = CreateTarget(targetType: WellKnownTargetTypes.AzureAppService);

        Assert.False(s_distributor.CanHandle(target));
    }

    [Fact]
    public void CanHandle_MissingResourceGroup_ReturnsFalse()
    {
        var target = CreateTarget(resourceGroup: "");

        Assert.False(s_distributor.CanHandle(target));
    }

    [Fact]
    public void CanHandle_MissingResourceName_ReturnsFalse()
    {
        var target = CreateTarget(resourceName: "");

        Assert.False(s_distributor.CanHandle(target));
    }

    [Fact]
    public void CanHandle_MissingEnvironmentNameParameter_ReturnsFalse()
    {
        var target = CreateTarget(parameters: new Dictionary<string, string>());

        Assert.False(s_distributor.CanHandle(target));
    }

    [Fact]
    public void CanHandle_BlankEnvironmentNameParameter_ReturnsFalse()
    {
        var target = CreateTarget(parameters: new Dictionary<string, string> { ["environmentName"] = "   " });

        Assert.False(s_distributor.CanHandle(target));
    }

    [Fact]
    public void CanHandle_AllRequiredFieldsPresent_ReturnsTrue()
    {
        var target = CreateTarget();

        Assert.True(s_distributor.CanHandle(target));
    }

    [Theory]
    [InlineData("keyVaultReference")]
    [InlineData("pfx")]
    [InlineData("")]
    public void CanHandle_RecognizedCertificateSource_ReturnsTrue(string certificateSource)
    {
        var target = CreateTarget(parameters: new Dictionary<string, string>
        {
            ["environmentName"] = "my-env",
            ["certificateSource"] = certificateSource
        });

        Assert.True(s_distributor.CanHandle(target));
    }

    [Fact]
    public void CanHandle_UnrecognizedCertificateSource_ReturnsFalse()
    {
        var target = CreateTarget(parameters: new Dictionary<string, string>
        {
            ["environmentName"] = "my-env",
            ["certificateSource"] = "something-else"
        });

        Assert.False(s_distributor.CanHandle(target));
    }

    [Fact]
    public void CanHandle_EnvironmentResourceGroupOverrideAlone_StillNeedsEnvironmentName()
    {
        var target = CreateTarget(parameters: new Dictionary<string, string>
        {
            ["environmentResourceGroup"] = "rg-shared-environment"
        });

        Assert.False(s_distributor.CanHandle(target));
    }

    private static DistributionTarget CreateTarget(
        string? targetType = null,
        string resourceGroup = "rg-containerapps",
        string resourceName = "my-app",
        IReadOnlyDictionary<string, string>? parameters = null) => new()
    {
        Id = "id-1",
        CertificateName = "example-com",
        TargetType = targetType ?? WellKnownTargetTypes.AzureContainerApps,
        ResourceGroup = resourceGroup,
        ResourceName = resourceName,
        Parameters = parameters ?? new Dictionary<string, string>
        {
            ["environmentName"] = "my-env"
        }
    };
}
