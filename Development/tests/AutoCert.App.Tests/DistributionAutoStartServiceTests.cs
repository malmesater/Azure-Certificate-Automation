using AutoCert.App.Services;
using AutoCert.Distribution;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class DistributionAutoStartServiceTests
{
    [Fact]
    public void ChangesWhatIsPushed_TickingAnotherService_IsAChange()
    {
        var before = Target(parameters: new() { ["services"] = "[\"iis\"]" });
        var after = Target(parameters: new() { ["services"] = "[\"iis\",\"rdgateway\"]" });

        Assert.True(DistributionAutoStartService.ChangesWhatIsPushed(before, after));
    }

    [Fact]
    public void ChangesWhatIsPushed_ChangingTheResource_IsAChange()
    {
        Assert.True(DistributionAutoStartService.ChangesWhatIsPushed(Target(resourceName: "web01"), Target(resourceName: "web02")));
        Assert.True(DistributionAutoStartService.ChangesWhatIsPushed(Target(resourceGroup: "rg-a"), Target(resourceGroup: "rg-b")));
        Assert.True(DistributionAutoStartService.ChangesWhatIsPushed(Target(subscriptionId: "sub-1"), Target(subscriptionId: "sub-2")));
    }

    [Fact]
    public void ChangesWhatIsPushed_SwitchingTheAutomationBackOn_IsAChange()
        => Assert.True(DistributionAutoStartService.ChangesWhatIsPushed(Target(enabled: false), Target(enabled: true)));

    [Fact]
    public void ChangesWhatIsPushed_DisabledAfterTheEdit_IsNever()
    {
        Assert.False(DistributionAutoStartService.ChangesWhatIsPushed(Target(enabled: true), Target(enabled: false)));
        Assert.False(DistributionAutoStartService.ChangesWhatIsPushed(Target(enabled: false, resourceName: "a"), Target(enabled: false, resourceName: "b")));
    }

    [Fact]
    public void ChangesWhatIsPushed_NothingChanged_IsNotAChange()
        => Assert.False(DistributionAutoStartService.ChangesWhatIsPushed(Target(parameters: new() { ["siteName"] = "Default Web Site" }), Target(parameters: new() { ["siteName"] = "Default Web Site" })));

    // The web form sends "" for an optional field left empty; that must not look like an edit.
    [Fact]
    public void ChangesWhatIsPushed_BlankAndMissingParameterAreTheSame()
        => Assert.False(DistributionAutoStartService.ChangesWhatIsPushed(Target(parameters: new() { ["hostName"] = "" }), Target(parameters: new())));

    [Fact]
    public void ChangesWhatIsPushed_OwnersTagsAndScopeAreNotPushed()
    {
        var before = Target(owners: ["a@contoso.example"], scope: "team-a");
        var after = Target(owners: ["b@contoso.example"], scope: "team-b");

        Assert.False(DistributionAutoStartService.ChangesWhatIsPushed(before, after));
    }

    private static DistributionTarget Target(
        string subscriptionId = "",
        string resourceGroup = "rg-servers",
        string resourceName = "web01",
        Dictionary<string, string>? parameters = null,
        bool enabled = true,
        string[]? owners = null,
        string? scope = null)
        => new()
        {
            Id = "id-1",
            CertificateName = "example-com",
            TargetType = WellKnownTargetTypes.ArcWindows,
            SubscriptionId = subscriptionId,
            ResourceGroup = resourceGroup,
            ResourceName = resourceName,
            Parameters = new Dictionary<string, string>(parameters ?? [], StringComparer.OrdinalIgnoreCase),
            Enabled = enabled,
            Owners = owners ?? [],
            Scope = scope
        };
}
