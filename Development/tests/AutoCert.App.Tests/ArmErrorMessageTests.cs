using AutoCert.App.Services;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class ArmErrorMessageTests
{
    [Fact]
    public void Describe_WithAnAppServiceError_NamesTheSettingAzureRefused()
    {
        const string content = "{\"Code\":\"BadRequest\",\"Message\":\"AppSetting with name 'AutoCert__ServiceDesk__a-b__ApiToken' is not allowed.\",\"Target\":null}";

        var message = ArmErrorMessage.Describe(400, content, "Service request failed.\nStatus: 400 (Bad Request)");

        Assert.Equal("Azure rejected the change (HTTP 400): AppSetting with name 'AutoCert__ServiceDesk__a-b__ApiToken' is not allowed.", message);
    }

    [Fact]
    public void Describe_WithTheCommonArmErrorShape_ReadsTheNestedMessage()
    {
        const string content = "{\"error\":{\"code\":\"InvalidTemplate\",\"message\":\"The template is invalid.\"}}";

        Assert.Contains("The template is invalid.", ArmErrorMessage.Describe(400, content, "ignored"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public void Describe_WhenAccessIsDenied_TellsWhichRoleIsNeeded(int status)
    {
        var message = ArmErrorMessage.Describe(status, "{\"error\":{\"message\":\"Not authorized.\"}}", "ignored");

        Assert.Contains("Website Contributor", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Describe_WhenAzureIsBusy_SaysToTryAgain()
    {
        var message = ArmErrorMessage.Describe(409, "{\"Message\":\"Another operation is in progress.\"}", "ignored");

        Assert.Contains("try again", message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json at all")]
    [InlineData("[1,2,3]")]
    public void Describe_WithoutAReadableBody_FallsBackToTheFirstLineOfTheExceptionText(string? content)
    {
        var message = ArmErrorMessage.Describe(500, content, "Service request failed.\nStatus: 500\n\nContent:\nlots and lots");

        Assert.Equal("Azure rejected the change (HTTP 500): Service request failed.", message);
    }
}
