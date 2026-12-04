using Azure.ResourceManager.Compute.Models;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace AutoCert.Distribution.Tests;

public sealed class AzureVirtualMachineLinuxDistributorTests
{
    private static readonly AzureVirtualMachineLinuxDistributor s_distributor = new(
        armClient: null!,
        secretClient: null!,
        options: Options.Create(new AzureDistributorOptions()),
        logger: NullLogger<AzureVirtualMachineLinuxDistributor>.Instance);

    [Theory]
    [InlineData("azure.vm.linux")]
    [InlineData("azure.vm.linux.nginx")]
    [InlineData("azure.vm.linux.apache2")]
    public void CanHandle_KnownAzureVmTargetTypes_ReturnsTrue(string targetType)
    {
        var target = CreateTarget(targetType: targetType);

        Assert.True(s_distributor.CanHandle(target));
    }

    [Theory]
    [InlineData("arc.linux")]
    [InlineData("arc.linux.nginx")]
    [InlineData("arc.linux.apache2")]
    [InlineData("arc.windows.iis")]
    [InlineData(WellKnownTargetTypes.AzureAppService)]
    [InlineData(WellKnownTargetTypes.AzureFrontDoor)]
    [InlineData(WellKnownTargetTypes.AzureApplicationGateway)]
    public void CanHandle_OtherTargetTypes_ReturnsFalse(string targetType)
    {
        var target = CreateTarget(targetType: targetType);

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
    public void MapRunCommandResult_NoInstanceView_ReturnsFailure()
    {
        var result = AzureVirtualMachineLinuxDistributor.MapRunCommandResult(CreateTarget(), DateTimeOffset.UtcNow, instanceView: null);

        Assert.Equal(DistributionOutcome.Failed, result.Outcome);
        Assert.Contains("(none)", result.Error);
    }

    [Fact]
    public void MapRunCommandResult_NonZeroExitCode_ReturnsFailureWithErrorDetail()
    {
        var instanceView = ArmComputeModelFactory.VirtualMachineRunCommandInstanceView(
            exitCode: 1,
            output: "some stdout",
            error: "nginx: [emerg] cert not found");

        var result = AzureVirtualMachineLinuxDistributor.MapRunCommandResult(CreateTarget(), DateTimeOffset.UtcNow, instanceView);

        Assert.Equal(DistributionOutcome.Failed, result.Outcome);
        Assert.Contains("nginx: [emerg] cert not found", result.Error);
    }

    [Fact]
    public void MapRunCommandResult_ZeroExitCodeWithNoChangeMarker_ReturnsSkipped()
    {
        var instanceView = ArmComputeModelFactory.VirtualMachineRunCommandInstanceView(
            exitCode: 0,
            output: $"[2026-01-01 00:00:00] {AzureVirtualMachineLinuxDistributor.NoChangeMarker}");

        var result = AzureVirtualMachineLinuxDistributor.MapRunCommandResult(CreateTarget(), DateTimeOffset.UtcNow, instanceView);

        Assert.Equal(DistributionOutcome.Skipped, result.Outcome);
    }

    [Fact]
    public void MapRunCommandResult_ZeroExitCodeWithoutNoChangeMarker_ReturnsSucceeded()
    {
        var instanceView = ArmComputeModelFactory.VirtualMachineRunCommandInstanceView(
            exitCode: 0,
            output: "[2026-01-01 00:00:00] Certificate updated and Nginx reloaded.");

        var result = AzureVirtualMachineLinuxDistributor.MapRunCommandResult(CreateTarget(), DateTimeOffset.UtcNow, instanceView);

        Assert.Equal(DistributionOutcome.Succeeded, result.Outcome);
    }

    [Fact]
    public void MapRunCommandResult_StructuredResultSucceeded_ReturnsSucceeded()
    {
        var output = "[2026-01-01 00:00:00] Certificate updated.\n##ACR-RESULT## status=SUCCEEDED thumbprint=ABC123DEF456 site=nginx bindings=1 reason=new-cert-reloaded";
        var instanceView = ArmComputeModelFactory.VirtualMachineRunCommandInstanceView(exitCode: 0, output: output);

        var result = AzureVirtualMachineLinuxDistributor.MapRunCommandResult(CreateTarget(), DateTimeOffset.UtcNow, instanceView, expectedThumbprint: "ABC123DEF456");

        Assert.Equal(DistributionOutcome.Succeeded, result.Outcome);
    }

    [Fact]
    public void MapRunCommandResult_StructuredResultWithThumbprintMismatch_ReturnsFailed()
    {
        var output = "[2026-01-01 00:00:00] Certificate updated.\n##ACR-RESULT## status=SUCCEEDED thumbprint=WRONGTHUMBPRINT site=nginx bindings=1 reason=new-cert-reloaded";
        var instanceView = ArmComputeModelFactory.VirtualMachineRunCommandInstanceView(exitCode: 0, output: output);

        var result = AzureVirtualMachineLinuxDistributor.MapRunCommandResult(CreateTarget(), DateTimeOffset.UtcNow, instanceView, expectedThumbprint: "ABC123DEF456");

        Assert.Equal(DistributionOutcome.Failed, result.Outcome);
        Assert.Contains("Thumbprint mismatch", result.Error);
    }

    [Fact]
    public void RenderScript_SubstitutesAllThreePlaceholdersAndLeavesRestUntouched()
    {
        const string template = "KEYVAULT_NAME=\"KEYVAULT-NAME\"\nCERT_NAME=\"CERTIFICATE-NAME\"\nEXPECTED_THUMBPRINT=\"EXPECTED-THUMBPRINT\"\n";

        var rendered = AzureVirtualMachineLinuxDistributor.RenderScript(template, "my-vault", "example-com", "ABC123DEF456");

        Assert.Contains("KEYVAULT_NAME=\"my-vault\"", rendered, StringComparison.Ordinal);
        Assert.Contains("CERT_NAME=\"example-com\"", rendered, StringComparison.Ordinal);
        Assert.Contains("EXPECTED_THUMBPRINT=\"ABC123DEF456\"", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("KEYVAULT-NAME", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("CERTIFICATE-NAME", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("EXPECTED-THUMBPRINT", rendered, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nginx", "/opt/autocert/renew-example-com-nginx.sh")]
    [InlineData("apache2", "/opt/autocert/renew-example-com-apache2.sh")]
    public void BuildScriptPath_IncludesWebServerSuffix(string service, string expectedPath)
    {
        var path = AzureVirtualMachineLinuxDistributor.BuildScriptPath("example-com", service);

        Assert.Equal(expectedPath, path);
    }

    [Fact]
    public void BuildScriptPath_SameCertificateDifferentWebServers_ProducesDistinctPaths()
    {
        var nginxPath = AzureVirtualMachineLinuxDistributor.BuildScriptPath("example-com", "nginx");
        var apache2Path = AzureVirtualMachineLinuxDistributor.BuildScriptPath("example-com", "apache2");

        Assert.NotEqual(nginxPath, apache2Path);
    }

    [Fact]
    public void EmbeddedTemplates_AreRegisteredWithExpectedLogicalNames()
    {
        var names = typeof(AzureVirtualMachineLinuxDistributor).Assembly.GetManifestResourceNames();

        Assert.Contains("AutoCert.Distribution.Templates.nginx-reload.sh", names);
        Assert.Contains("AutoCert.Distribution.Templates.apache2-reload.sh", names);
    }

    [Fact]
    public void RenderScript_AppliedToRealEmbeddedTemplate_LeavesNoPlaceholders()
    {
        var template = RunCommandScripts.LoadTemplate(typeof(AzureVirtualMachineLinuxDistributor).Assembly, "AutoCert.Distribution.Templates.apache2-reload.sh");

        var rendered = AzureVirtualMachineLinuxDistributor.RenderScript(template, "my-vault", "example-com", "ABCDEF0123456789ABCDEF0123456789ABCDEF01");

        Assert.DoesNotContain("KEYVAULT-NAME", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("CERTIFICATE-NAME", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("EXPECTED-THUMBPRINT", rendered, StringComparison.Ordinal);
    }

    private static DistributionTarget CreateTarget(
        string? targetType = null,
        string resourceGroup = "rg-servers",
        string resourceName = "web01") => new()
    {
        Id = "id-1",
        CertificateName = "example-com",
        TargetType = targetType ?? WellKnownTargetTypes.AzureVmLinuxNginx,
        ResourceGroup = resourceGroup,
        ResourceName = resourceName
    };
}
