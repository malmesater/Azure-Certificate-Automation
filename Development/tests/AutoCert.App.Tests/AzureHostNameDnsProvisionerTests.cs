using AutoCert.App.Providers;
using AutoCert.App.Services;
using AutoCert.Distribution;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class AzureHostNameDnsProvisionerTests
{
    // Mirrors the record shape AzureAppServiceDistributor builds — the provisioner itself
    // is shape-agnostic, but a realistic record list makes for a realistic test.
    private static readonly DnsRecordSpec[] s_appServiceStyleRecords =
    [
        new("asuid.", DnsRecordKind.Txt, "verification-id"),
        new("", DnsRecordKind.Cname, "site.azurewebsites.net")
    ];

    [Fact]
    public async Task ProvisionAsync_NoCapableProviderConfigured_ThrowsNotSupportedException()
    {
        var provider = new TestDnsProvider("Cloudflare", [CreateZone("example.com")]); // supportsCustomDomainProvisioning defaults to false
        var provisioner = new AzureHostNameDnsProvisioner([provider]);

        var ex = await Assert.ThrowsAsync<NotSupportedException>(
            () => provisioner.ProvisionAsync("app.example.com", s_appServiceStyleRecords, TestContext.Current.CancellationToken));

        Assert.Contains("app.example.com", ex.Message);
    }

    [Fact]
    public async Task ProvisionAsync_NoMatchingZone_ThrowsInvalidOperationException()
    {
        var provider = new TestDnsProvider("Azure DNS", [CreateZone("other.com")], supportsCustomDomainProvisioning: true);
        var provisioner = new AzureHostNameDnsProvisioner([provider]);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => provisioner.ProvisionAsync("app.example.com", s_appServiceStyleRecords, TestContext.Current.CancellationToken));

        Assert.Contains("app.example.com", ex.Message);
    }

    [Fact]
    public async Task ProvisionAsync_ApexHostName_ThrowsNotSupportedException()
    {
        var provider = new TestDnsProvider("Azure DNS", [CreateZone("example.com")], supportsCustomDomainProvisioning: true);
        var provisioner = new AzureHostNameDnsProvisioner([provider]);

        var ex = await Assert.ThrowsAsync<NotSupportedException>(
            () => provisioner.ProvisionAsync("example.com", s_appServiceStyleRecords, TestContext.Current.CancellationToken));

        Assert.Contains("apex", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(provider.CreatedCnameRecords);
    }

    [Fact]
    public async Task ProvisionAsync_MatchingSubdomain_CreatesEveryRecord_ReturnsPropagationDelay()
    {
        var provider = new TestDnsProvider(
            "Azure DNS",
            [CreateZone("example.com")],
            propagationDelay: TimeSpan.FromSeconds(10),
            supportsCustomDomainProvisioning: true);
        var provisioner = new AzureHostNameDnsProvisioner([provider]);

        var delay = await provisioner.ProvisionAsync("app.example.com", s_appServiceStyleRecords, TestContext.Current.CancellationToken);

        Assert.Equal(TimeSpan.FromSeconds(10), delay);
        var cname = Assert.Single(provider.CreatedCnameRecords);
        Assert.Equal("app", cname.RelativeRecordName);
        Assert.Equal("site.azurewebsites.net", cname.TargetHostName);
        var txt = Assert.Single(provider.CreatedTxtRecords);
        Assert.Equal("asuid.app", txt.RelativeRecordName);
        Assert.Equal(["verification-id"], txt.Values);
    }

    [Fact]
    public async Task ProvisionAsync_UsesRecordKindAndPrefixForEachSpec()
    {
        var provider = new TestDnsProvider("Azure DNS", [CreateZone("example.com")], supportsCustomDomainProvisioning: true);
        var provisioner = new AzureHostNameDnsProvisioner([provider]);

        // A Front-Door-style record set: different verification-record prefix, no bare CNAME.
        var records = new DnsRecordSpec[] { new("_dnsauth.", DnsRecordKind.Txt, "validation-token") };

        await provisioner.ProvisionAsync("app.example.com", records, TestContext.Current.CancellationToken);

        Assert.Empty(provider.CreatedCnameRecords);
        var txt = Assert.Single(provider.CreatedTxtRecords);
        Assert.Equal("_dnsauth.app", txt.RelativeRecordName);
        Assert.Equal(["validation-token"], txt.Values);
    }

    [Fact]
    public async Task ProvisionAsync_OnlyConsidersProvidersThatSupportCustomDomainProvisioning()
    {
        var incapableProvider = new TestDnsProvider("Cloudflare", [CreateZone("example.com")]);
        var capableProvider = new TestDnsProvider("Azure DNS", [CreateZone("example.com")], supportsCustomDomainProvisioning: true);
        var provisioner = new AzureHostNameDnsProvisioner([incapableProvider, capableProvider]);

        await provisioner.ProvisionAsync("app.example.com", s_appServiceStyleRecords, TestContext.Current.CancellationToken);

        Assert.Empty(incapableProvider.CreatedCnameRecords);
        Assert.Single(capableProvider.CreatedCnameRecords);
    }

    [Fact]
    public async Task RequiresManualBindingAsync_ApexHostName_ReturnsTrue()
    {
        var provider = new TestDnsProvider("Azure DNS", [CreateZone("example.com")], supportsCustomDomainProvisioning: true);
        var provisioner = new AzureHostNameDnsProvisioner([provider]);

        var result = await provisioner.RequiresManualBindingAsync("example.com", TestContext.Current.CancellationToken);

        Assert.True(result);
    }

    [Fact]
    public async Task RequiresManualBindingAsync_NoMatchingZone_ReturnsTrue()
    {
        var provider = new TestDnsProvider("Azure DNS", [CreateZone("other.com")], supportsCustomDomainProvisioning: true);
        var provisioner = new AzureHostNameDnsProvisioner([provider]);

        var result = await provisioner.RequiresManualBindingAsync("app.example.com", TestContext.Current.CancellationToken);

        Assert.True(result);
    }

    [Fact]
    public async Task RequiresManualBindingAsync_BindableSubdomain_ReturnsFalse_WithoutCreatingAnyRecords()
    {
        var provider = new TestDnsProvider("Azure DNS", [CreateZone("example.com")], supportsCustomDomainProvisioning: true);
        var provisioner = new AzureHostNameDnsProvisioner([provider]);

        var result = await provisioner.RequiresManualBindingAsync("app.example.com", TestContext.Current.CancellationToken);

        Assert.False(result);
        Assert.Empty(provider.CreatedCnameRecords);
        Assert.Empty(provider.CreatedTxtRecords);
    }

    private static DnsZone CreateZone(string name)
    {
        var provider = new TestDnsProvider("placeholder");

        return new DnsZone(provider) { Id = name, Name = name };
    }
}
