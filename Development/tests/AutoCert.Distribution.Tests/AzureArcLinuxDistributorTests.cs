using Azure.ResourceManager.HybridCompute.Models;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace AutoCert.Distribution.Tests;

public sealed class AzureArcLinuxDistributorTests
{
    private static readonly AzureArcLinuxDistributor s_distributor = new(
        armClient: null!,
        secretClient: null!,
        options: Options.Create(new AzureDistributorOptions()),
        logger: NullLogger<AzureArcLinuxDistributor>.Instance);

    [Theory]
    [InlineData("arc.linux")]
    [InlineData("arc.linux.nginx")]
    [InlineData("arc.linux.apache2")]
    public void CanHandle_KnownArcTargetTypes_ReturnsTrue(string targetType)
    {
        var target = CreateTarget(targetType: targetType);

        Assert.True(s_distributor.CanHandle(target));
    }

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
    public void MapRunCommandResult_NoInstanceView_ReturnsFailure()
    {
        var result = AzureArcLinuxDistributor.MapRunCommandResult(CreateTarget(), DateTimeOffset.UtcNow, instanceView: null);

        Assert.Equal(DistributionOutcome.Failed, result.Outcome);
        Assert.Contains("(none)", result.Error);
    }

    [Fact]
    public void MapRunCommandResult_NonZeroExitCode_ReturnsFailureWithErrorDetail()
    {
        var instanceView = ArmHybridComputeModelFactory.MachineRunCommandInstanceView(
            exitCode: 1,
            output: "some stdout",
            error: "nginx: [emerg] cert not found");

        var result = AzureArcLinuxDistributor.MapRunCommandResult(CreateTarget(), DateTimeOffset.UtcNow, instanceView);

        Assert.Equal(DistributionOutcome.Failed, result.Outcome);
        Assert.Contains("nginx: [emerg] cert not found", result.Error);
    }

    [Fact]
    public void MapRunCommandResult_ZeroExitCodeWithNoChangeMarker_ReturnsSkipped()
    {
        var instanceView = ArmHybridComputeModelFactory.MachineRunCommandInstanceView(
            exitCode: 0,
            output: $"[2026-01-01 00:00:00] {AzureArcLinuxDistributor.NoChangeMarker}");

        var result = AzureArcLinuxDistributor.MapRunCommandResult(CreateTarget(), DateTimeOffset.UtcNow, instanceView);

        Assert.Equal(DistributionOutcome.Skipped, result.Outcome);
    }

    [Fact]
    public void MapRunCommandResult_ZeroExitCodeWithoutNoChangeMarker_ReturnsSucceeded()
    {
        var instanceView = ArmHybridComputeModelFactory.MachineRunCommandInstanceView(
            exitCode: 0,
            output: "[2026-01-01 00:00:00] Certificate updated and Nginx reloaded.");

        var result = AzureArcLinuxDistributor.MapRunCommandResult(CreateTarget(), DateTimeOffset.UtcNow, instanceView);

        Assert.Equal(DistributionOutcome.Succeeded, result.Outcome);
    }

    [Fact]
    public void MapRunCommandResult_StructuredResultSucceeded_ReturnsSucceeded()
    {
        var output = "[2026-01-01 00:00:00] Certificate updated.\n##ACR-RESULT## status=SUCCEEDED thumbprint=ABC123DEF456 site=nginx bindings=1 reason=new-cert-reloaded";
        var instanceView = ArmHybridComputeModelFactory.MachineRunCommandInstanceView(exitCode: 0, output: output);

        var result = AzureArcLinuxDistributor.MapRunCommandResult(CreateTarget(), DateTimeOffset.UtcNow, instanceView, expectedThumbprint: "ABC123DEF456");

        Assert.Equal(DistributionOutcome.Succeeded, result.Outcome);
    }

    [Fact]
    public void MapRunCommandResult_StructuredResultWithThumbprintMismatch_ReturnsFailed()
    {
        var output = "[2026-01-01 00:00:00] Certificate updated.\n##ACR-RESULT## status=SUCCEEDED thumbprint=WRONGTHUMBPRINT site=nginx bindings=1 reason=new-cert-reloaded";
        var instanceView = ArmHybridComputeModelFactory.MachineRunCommandInstanceView(exitCode: 0, output: output);

        var result = AzureArcLinuxDistributor.MapRunCommandResult(CreateTarget(), DateTimeOffset.UtcNow, instanceView, expectedThumbprint: "ABC123DEF456");

        Assert.Equal(DistributionOutcome.Failed, result.Outcome);
        Assert.Contains("Thumbprint mismatch", result.Error);
    }

    [Fact]
    public void MapRunCommandResult_StructuredResultTimeout_ReturnsFailed()
    {
        var output = "[2026-01-01 00:00:00] Waiting for sync.\n##ACR-RESULT## status=FAILED thumbprint= site=nginx bindings=1 reason=cert-not-synced-timeout";
        var instanceView = ArmHybridComputeModelFactory.MachineRunCommandInstanceView(exitCode: 1, output: output);

        var result = AzureArcLinuxDistributor.MapRunCommandResult(CreateTarget(), DateTimeOffset.UtcNow, instanceView);

        Assert.Equal(DistributionOutcome.Failed, result.Outcome);
        Assert.Contains("cert-not-synced-timeout", result.Error);
    }

    [Fact]
    public void RenderScript_SubstitutesAllThreePlaceholdersAndLeavesRestUntouched()
    {
        const string template = "KEYVAULT_NAME=\"KEYVAULT-NAME\"\nCERT_NAME=\"CERTIFICATE-NAME\"\nEXPECTED_THUMBPRINT=\"EXPECTED-THUMBPRINT\"\n";

        var rendered = AzureArcLinuxDistributor.RenderScript(template, "my-vault", "example-com", "ABC123DEF456");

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
        var path = AzureArcLinuxDistributor.BuildScriptPath("example-com", service);

        Assert.Equal(expectedPath, path);
    }

    [Fact]
    public void BuildScriptPath_SameCertificateDifferentWebServers_ProducesDistinctPaths()
    {
        var nginxPath = AzureArcLinuxDistributor.BuildScriptPath("example-com", "nginx");
        var apache2Path = AzureArcLinuxDistributor.BuildScriptPath("example-com", "apache2");

        Assert.NotEqual(nginxPath, apache2Path);
    }

    [Fact]
    public void EmbeddedTemplates_AreRegisteredWithExpectedLogicalNames()
    {
        var names = typeof(AzureArcLinuxDistributor).Assembly.GetManifestResourceNames();

        Assert.Contains("AutoCert.Distribution.Templates.nginx-reload.sh", names);
        Assert.Contains("AutoCert.Distribution.Templates.apache2-reload.sh", names);
    }

    [Fact]
    public void RenderScript_AppliedToRealEmbeddedTemplate_LeavesNoPlaceholders()
    {
        var template = RunCommandScripts.LoadTemplate(typeof(AzureArcLinuxDistributor).Assembly, "AutoCert.Distribution.Templates.nginx-reload.sh");

        var rendered = AzureArcLinuxDistributor.RenderScript(template, "my-vault", "example-com", "ABCDEF0123456789ABCDEF0123456789ABCDEF01");

        Assert.DoesNotContain("KEYVAULT-NAME", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("CERTIFICATE-NAME", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("EXPECTED-THUMBPRINT", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpectedThumbprintGuardPattern_AcceptsRealThumbprintButRejectsUnrenderedPlaceholder()
    {
        // Regression test for the same self-referential substitution hazard
        // AzureArcWindowsDistributorTests documents for Bind-Cert.ps1: a literal-text comparison
        // against the placeholder string would itself get rewritten by RenderLinuxScript's global
        // find/replace. Reload-Cert.sh instead validates by shape (40 hex chars).
        const string thumbprintShapePattern = "^[A-Fa-f0-9]{40}$";

        Assert.Matches(thumbprintShapePattern, "ABCDEF0123456789ABCDEF0123456789ABCDEF01");
        Assert.DoesNotMatch(thumbprintShapePattern, "EXPECTED-THUMBPRINT");
    }

    private static DistributionTarget CreateTarget(
        string? targetType = null,
        string resourceGroup = "rg-servers",
        string resourceName = "web01") => new()
    {
        Id = "id-1",
        CertificateName = "example-com",
        TargetType = targetType ?? WellKnownTargetTypes.ArcLinuxNginx,
        ResourceGroup = resourceGroup,
        ResourceName = resourceName
    };
}
