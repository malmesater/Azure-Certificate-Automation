using AutoCert.App.Functions.Orchestration;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class DistributionRetryTests
{
    [Theory]
    [InlineData("Failed to install/update the Azure Key Vault VM extension on Arc machine 'mint-rdgw001': An extension of type AzureKeyVaultForWindows is still processing.\nStatus: 409 (Conflict)\nErrorCode: HCRP409")]
    [InlineData("Service request failed.\nStatus: 429 (Too Many Requests)")]
    [InlineData("Service request failed.\nStatus: 503 (Service Unavailable)")]
    [InlineData("The operation timed out.\nStatus: 504 (Gateway Timeout)")]
    public void IsTransientFailure_ForAConflictOrThrottle_IsTrue(string error)
    {
        Assert.True(CertificateDistributionOrchestrator.IsTransientFailure(error));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Service request failed.\nStatus: 403 (Forbidden)")]
    [InlineData("Service request failed.\nStatus: 404 (Not Found)")]
    [InlineData("The certificate-renewal script exited with code 1.")]
    public void IsTransientFailure_ForAFailureThatWillNotClear_IsFalse(string? error)
    {
        Assert.False(CertificateDistributionOrchestrator.IsTransientFailure(error));
    }
}
