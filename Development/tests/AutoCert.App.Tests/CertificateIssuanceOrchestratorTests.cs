using AutoCert.App.Functions.Orchestration;
using AutoCert.App.Models;

using Microsoft.DurableTask.Client;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class CertificateIssuanceOrchestratorTests
{
    [Fact]
    public void GetInstanceId_SameTarget_IsDeterministic()
    {
        var target = new VaultCertificateRef("my-vault", "example-com");

        var first = CertificateIssuanceOrchestrator.GetInstanceId(target);
        var second = CertificateIssuanceOrchestrator.GetInstanceId(target);

        Assert.Equal(first, second);
    }

    [Fact]
    public void GetInstanceId_DifferentCertificateName_ProducesDistinctId()
    {
        var first = CertificateIssuanceOrchestrator.GetInstanceId(new VaultCertificateRef("my-vault", "example-com"));
        var second = CertificateIssuanceOrchestrator.GetInstanceId(new VaultCertificateRef("my-vault", "other-com"));

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void GetInstanceId_NeverCollidesWithSchedulerInstanceId()
    {
        // Regression guard for the whole fix's safety invariant: AddCertificate/RenewCertificate
        // schedule a top-level IssueCertificate instance under this id, while
        // CertificateRenewalSchedulerOrchestrator's own long-running singleton loop (a DIFFERENT
        // orchestrator) occupies GetInstanceId's id for the same vault/certificate. If the two ever
        // produced the same string, a manual renewal could get silently swallowed by (or collide
        // with) the automatic scheduler's own instance.
        var target = new VaultCertificateRef("my-vault", "example-com");

        var issuanceInstanceId = CertificateIssuanceOrchestrator.GetInstanceId(target);
        var schedulerInstanceId = CertificateRenewalSchedulerOrchestrator.GetInstanceId(target);

        Assert.NotEqual(issuanceInstanceId, schedulerInstanceId);
    }

    [Fact]
    public void IsInFlight_NullInstance_ReturnsFalse()
    {
        Assert.False(CertificateIssuanceOrchestrator.IsInFlight(null));
    }

    [Theory]
    [InlineData(OrchestrationRuntimeStatus.Running)]
    [InlineData(OrchestrationRuntimeStatus.Pending)]
    [InlineData(OrchestrationRuntimeStatus.Suspended)]
    public void IsInFlight_NonTerminalStatus_ReturnsTrue(OrchestrationRuntimeStatus status)
    {
        var instance = CreateInstance(status);

        Assert.True(CertificateIssuanceOrchestrator.IsInFlight(instance));
    }

    [Theory]
    [InlineData(OrchestrationRuntimeStatus.Completed)]
    [InlineData(OrchestrationRuntimeStatus.Failed)]
    [InlineData(OrchestrationRuntimeStatus.Terminated)]
    public void IsInFlight_TerminalStatus_ReturnsFalse(OrchestrationRuntimeStatus status)
    {
        var instance = CreateInstance(status);

        Assert.False(CertificateIssuanceOrchestrator.IsInFlight(instance));
    }

    private static OrchestrationMetadata CreateInstance(OrchestrationRuntimeStatus status)
        => new("IssueCertificate", "test-instance-id") { RuntimeStatus = status };
}
