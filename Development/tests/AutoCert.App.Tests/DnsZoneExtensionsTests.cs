using AutoCert.App.Extensions;
using AutoCert.App.Providers;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class DnsZoneExtensionsTests
{
    [Theory]
    [InlineData("staging.example.com")]
    [InlineData("www.staging.example.com")]
    public void FindDnsZone_WithParentAndChildZones_ReturnsMostSpecificZone(string dnsName)
    {
        var provider = new TestDnsProvider("Test DNS");
        var zones = new[]
        {
            CreateZone(provider, "root", "example.com"),
            CreateZone(provider, "staging", "staging.example.com")
        };

        var zone = zones.FindDnsZone(dnsName);

        Assert.NotNull(zone);
        Assert.Equal("staging.example.com", zone.Name);
    }

    [Fact]
    public void FindDnsZone_WithDifferentCasing_ReturnsMatchingZone()
    {
        var provider = new TestDnsProvider("Test DNS");
        var zones = new[] { CreateZone(provider, "root", "example.com") };

        var zone = zones.FindDnsZone("WWW.EXAMPLE.COM");

        Assert.NotNull(zone);
        Assert.Equal("example.com", zone.Name);
    }

    [Fact]
    public void FindDnsZone_WithNonBoundarySuffix_ReturnsNull()
    {
        var provider = new TestDnsProvider("Test DNS");
        var zones = new[] { CreateZone(provider, "root", "example.com") };

        var zone = zones.FindDnsZone("badexample.com");

        Assert.Null(zone);
    }

    [Theory]
    [InlineData("example.com", "example.com", "")]
    [InlineData("app.example.com", "example.com", "app")]
    [InlineData("a.b.example.com", "example.com", "a.b")]
    [InlineData("APP.EXAMPLE.COM", "example.com", "APP")]
    public void GetRelativeRecordName_ReturnsExpectedResult(string dnsRecordName, string zoneName, string expected)
    {
        var zone = CreateZone(new TestDnsProvider("Test DNS"), zoneName, zoneName);

        var result = DnsZoneExtensions.GetRelativeRecordName(dnsRecordName, zone);

        Assert.Equal(expected, result);
    }

    private static DnsZone CreateZone(TestDnsProvider provider, string id, string name) => new(provider)
    {
        Id = id,
        Name = name
    };
}
