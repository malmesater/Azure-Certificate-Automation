using AutoCert.App.Models;
using AutoCert.App.Options;
using AutoCert.App.Services;

using Azure.Core;

using Microsoft.Extensions.Logging.Abstractions;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class ComplianceReportingServiceTests
{
    [Fact]
    public async Task PublishAsync_WithNoComplianceReportingConfigured_DoesNotThrow()
    {
        var service = CreateService(new AutoCertOptions
        {
            VaultBaseUrl = "https://example.vault.azure.net/",
            SelfResourceId = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg/providers/Microsoft.Web/sites/example",
            ComplianceReporting = null
        });

        await service.PublishAsync(CreateEvent(), TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(null, "dcr-immutable-id", "Custom-Stream")]
    [InlineData("https://dce.ingest.example.com", null, "Custom-Stream")]
    [InlineData("https://dce.ingest.example.com", "dcr-immutable-id", null)]
    public async Task PublishAsync_WithIncompleteComplianceReportingOptions_DoesNotThrow(string? endpoint, string? ruleId, string? streamName)
    {
        var service = CreateService(new AutoCertOptions
        {
            VaultBaseUrl = "https://example.vault.azure.net/",
            SelfResourceId = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg/providers/Microsoft.Web/sites/example",
            ComplianceReporting = new ComplianceReportingOptions
            {
                DataCollectionEndpoint = endpoint,
                DataCollectionRuleId = ruleId,
                StreamName = streamName
            }
        });

        await service.PublishAsync(CreateEvent(), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task PublishAsync_WithMalformedEndpoint_DoesNotThrow()
    {
        var service = CreateService(new AutoCertOptions
        {
            VaultBaseUrl = "https://example.vault.azure.net/",
            SelfResourceId = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg/providers/Microsoft.Web/sites/example",
            ComplianceReporting = new ComplianceReportingOptions
            {
                DataCollectionEndpoint = "not-a-valid-uri",
                DataCollectionRuleId = "dcr-immutable-id",
                StreamName = "Custom-Stream"
            }
        });

        await service.PublishAsync(CreateEvent(), TestContext.Current.CancellationToken);
    }

    private static ComplianceEvent CreateEvent() => new()
    {
        TimeGenerated = DateTimeOffset.Parse("2026-09-02T00:00:00Z"),
        EventType = "CertificateEvaluated",
        ResourceType = "Certificate",
        ResourceName = "example-com",
        Outcome = "Scheduled"
    };

    private static ComplianceReportingService CreateService(AutoCertOptions options) =>
        new(Microsoft.Extensions.Options.Options.Create(options), new FakeTokenCredential(), NullLogger<ComplianceReportingService>.Instance);

    private sealed class FakeTokenCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
            => new("fake-token", DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
            => new(GetToken(requestContext, cancellationToken));
    }
}
