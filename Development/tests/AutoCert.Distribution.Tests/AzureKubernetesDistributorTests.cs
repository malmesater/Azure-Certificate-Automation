using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace AutoCert.Distribution.Tests;

public sealed class AzureKubernetesDistributorTests
{
    private static readonly AzureKubernetesDistributor s_distributor = new(
        armClient: null!,
        tokenCredential: null!,
        options: Options.Create(new AzureDistributorOptions()),
        logger: NullLogger<AzureKubernetesDistributor>.Instance);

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

    [Theory]
    [InlineData("namespace")]
    [InlineData("secretProviderClassName")]
    [InlineData("secretName")]
    [InlineData("identityClientId")]
    public void CanHandle_MissingRequiredParameter_ReturnsFalse(string parameterToOmit)
    {
        var parameters = CreateCompleteParameters();
        parameters.Remove(parameterToOmit);

        var target = CreateTarget(parameters: parameters);

        Assert.False(s_distributor.CanHandle(target));
    }

    [Fact]
    public void CanHandle_AllRequiredFieldsPresent_ReturnsTrue()
    {
        var target = CreateTarget();

        Assert.True(s_distributor.CanHandle(target));
    }

    private static Dictionary<string, string> CreateCompleteParameters() => new()
    {
        ["namespace"] = "web",
        ["secretProviderClassName"] = "example-com-spc",
        ["secretName"] = "example-com-tls",
        ["identityClientId"] = "11111111-1111-1111-1111-111111111111"
    };

    private static DistributionTarget CreateTarget(
        string? targetType = null,
        string resourceGroup = "rg-aks",
        string resourceName = "my-cluster",
        IReadOnlyDictionary<string, string>? parameters = null) => new()
    {
        Id = "id-1",
        CertificateName = "example-com",
        TargetType = targetType ?? WellKnownTargetTypes.AzureAks,
        ResourceGroup = resourceGroup,
        ResourceName = resourceName,
        Parameters = parameters ?? CreateCompleteParameters()
    };
}
