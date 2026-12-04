using Azure.ResourceManager.AppService;
using Azure.ResourceManager.AppService.Models;

using Xunit;

namespace AutoCert.Distribution.Tests;

public sealed class AzureAppServiceDistributorTests
{
    [Fact]
    public void IntersectHostNames_ExactMatch_IsCaseInsensitive()
    {
        var result = AzureAppServiceDistributor.IntersectHostNames(
            ["Support.Example.com"],
            ["support.example.com", "other.example.com"]);

        var only = Assert.Single(result);
        Assert.Equal("support.example.com", only);
    }

    [Theory]
    [InlineData("foo.example.com", true)]
    [InlineData("bar.example.com", true)]
    [InlineData("example.com", false)] // wildcard doesn't cover the bare apex
    [InlineData("a.b.example.com", false)] // wildcard matches exactly one label
    public void IntersectHostNames_Wildcard_MatchesSingleLabelOnly(string siteHostName, bool expectMatch)
    {
        var result = AzureAppServiceDistributor.IntersectHostNames(["*.example.com"], [siteHostName]);

        Assert.Equal(expectMatch, result.Contains(siteHostName));
    }

    [Fact]
    public void IntersectHostNames_NoMatch_ReturnsEmpty()
    {
        var result = AzureAppServiceDistributor.IntersectHostNames(["example.com"], ["other.com"]);

        Assert.Empty(result);
    }

    [Fact]
    public void IntersectHostNames_DeduplicatesAndSkipsBlankEntries()
    {
        var result = AzureAppServiceDistributor.IntersectHostNames(
            ["example.com"],
            ["example.com", "EXAMPLE.COM", "", "   "]);

        Assert.Single(result);
    }

    [Fact]
    public void ResolveSubscriptionId_WithBlankTargetSubscription_FallsBackToSelfResourceId()
    {
        var result = AzureAppServiceDistributor.ResolveSubscriptionId(
            null,
            "/subscriptions/11111111-1111-1111-1111-111111111111/resourceGroups/rg/providers/Microsoft.Web/sites/bot");

        Assert.Equal("11111111-1111-1111-1111-111111111111", result);
    }

    [Fact]
    public void ResolveSubscriptionId_WithExplicitTargetSubscription_UsesIt()
    {
        var result = AzureAppServiceDistributor.ResolveSubscriptionId(
            "22222222-2222-2222-2222-222222222222",
            "/subscriptions/11111111-1111-1111-1111-111111111111/resourceGroups/rg/providers/Microsoft.Web/sites/bot");

        Assert.Equal("22222222-2222-2222-2222-222222222222", result);
    }

    [Fact]
    public void IsUpToDate_MatchingThumbprintAndSniEnabled_ReturnsTrue()
    {
        var data = new HostNameBindingData { SslState = HostNameBindingSslState.SniEnabled, ThumbprintString = "ABCDEF" };

        Assert.True(AzureAppServiceDistributor.IsUpToDate(data, "abcdef"));
    }

    [Fact]
    public void IsUpToDate_DifferentThumbprint_ReturnsFalse()
    {
        var data = new HostNameBindingData { SslState = HostNameBindingSslState.SniEnabled, ThumbprintString = "ABCDEF" };

        Assert.False(AzureAppServiceDistributor.IsUpToDate(data, "123456"));
    }

    [Fact]
    public void IsUpToDate_SslDisabled_ReturnsFalseEvenWithMatchingThumbprint()
    {
        var data = new HostNameBindingData { SslState = HostNameBindingSslState.Disabled, ThumbprintString = "ABCDEF" };

        Assert.False(AzureAppServiceDistributor.IsUpToDate(data, "ABCDEF"));
    }
}
