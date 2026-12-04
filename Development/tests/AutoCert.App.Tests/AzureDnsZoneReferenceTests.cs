using AutoCert.App.Providers;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class AzureDnsZoneReferenceTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Parse_WithBlankInput_ReturnsEmpty(string? raw)
    {
        var result = AzureDnsZoneReference.Parse(raw);

        Assert.Empty(result);
    }

    [Fact]
    public void Parse_WithSingleEntry_ReturnsResourceGroupAndZoneNameWithNoSubscription()
    {
        var result = AzureDnsZoneReference.Parse("rg-dns/it-labb.se");

        var entry = Assert.Single(result);
        Assert.Null(entry.SubscriptionId);
        Assert.Equal("rg-dns", entry.ResourceGroup);
        Assert.Equal("it-labb.se", entry.ZoneName);
    }

    [Fact]
    public void Parse_WithSubscriptionPrefixedEntry_ReturnsSubscriptionResourceGroupAndZoneName()
    {
        var result = AzureDnsZoneReference.Parse("00000000-0000-0000-0000-000000000000/rg-dns/it-labb.se");

        var entry = Assert.Single(result);
        Assert.Equal("00000000-0000-0000-0000-000000000000", entry.SubscriptionId);
        Assert.Equal("rg-dns", entry.ResourceGroup);
        Assert.Equal("it-labb.se", entry.ZoneName);
    }

    [Fact]
    public void Parse_WithCommaSeparatedEntries_ReturnsAll()
    {
        var result = AzureDnsZoneReference.Parse("rg-dns/it-labb.se, sub-2/rg-other/example.com");

        Assert.Equal(2, result.Count);
        Assert.Equal((null, "rg-dns", "it-labb.se"), result[0]);
        Assert.Equal(("sub-2", "rg-other", "example.com"), result[1]);
    }

    [Fact]
    public void Parse_WithNewlineSeparatedEntries_ReturnsAll()
    {
        var result = AzureDnsZoneReference.Parse("rg-dns/it-labb.se\nrg-other/example.com\r\n");

        Assert.Equal(2, result.Count);
        Assert.Equal((null, "rg-dns", "it-labb.se"), result[0]);
        Assert.Equal((null, "rg-other", "example.com"), result[1]);
    }

    [Theory]
    [InlineData("it-labb.se")]
    [InlineData("/it-labb.se")]
    [InlineData("rg-dns/")]
    [InlineData("a/b/")]
    [InlineData("a//it-labb.se")]
    [InlineData("a/b/c/d")]
    public void Parse_WithMalformedEntry_SkipsIt(string raw)
    {
        var result = AzureDnsZoneReference.Parse(raw);

        Assert.Empty(result);
    }
}
