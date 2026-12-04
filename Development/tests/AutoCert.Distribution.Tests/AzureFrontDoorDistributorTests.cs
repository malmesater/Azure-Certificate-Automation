using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace AutoCert.Distribution.Tests;

public sealed class AzureFrontDoorDistributorTests
{
    private static readonly AzureFrontDoorDistributor s_distributor = new(
        armClient: null!,
        options: Options.Create(new AzureDistributorOptions()),
        dnsProvisioner: null!,
        logger: NullLogger<AzureFrontDoorDistributor>.Instance);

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
    public void CanHandle_MissingEndpointNameParameter_ReturnsFalse()
    {
        var target = CreateTarget(parameters: new Dictionary<string, string> { ["routeName"] = "default-route" });

        Assert.False(s_distributor.CanHandle(target));
    }

    [Fact]
    public void CanHandle_MissingRouteNameParameter_ReturnsFalse()
    {
        var target = CreateTarget(parameters: new Dictionary<string, string> { ["endpointName"] = "my-endpoint" });

        Assert.False(s_distributor.CanHandle(target));
    }

    [Fact]
    public void CanHandle_AllRequiredFieldsPresent_ReturnsTrue()
    {
        var target = CreateTarget();

        Assert.True(s_distributor.CanHandle(target));
    }

    [Theory]
    [InlineData("app.example.com", "app-example-com")]
    [InlineData("example.com", "example-com")]
    public void ToCustomDomainResourceName_ReplacesDotsWithHyphens(string hostName, string expected)
    {
        Assert.Equal(expected, AzureFrontDoorDistributor.ToCustomDomainResourceName(hostName));
    }

    private static DistributionTarget CreateTarget(
        string? targetType = null,
        string resourceGroup = "rg-frontdoor",
        string resourceName = "my-profile",
        IReadOnlyDictionary<string, string>? parameters = null) => new()
    {
        Id = "id-1",
        CertificateName = "example-com",
        TargetType = targetType ?? WellKnownTargetTypes.AzureFrontDoor,
        ResourceGroup = resourceGroup,
        ResourceName = resourceName,
        Parameters = parameters ?? new Dictionary<string, string>
        {
            ["endpointName"] = "my-endpoint",
            ["routeName"] = "default-route"
        }
    };
}
