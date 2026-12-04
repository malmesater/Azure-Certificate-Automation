using System.Security.Cryptography.X509Certificates;

using AutoCert.App.Infrastructure;
using AutoCert.App.Models;
using AutoCert.App.Services;
using AutoCert.Distribution;
using AutoCert.Distribution.Registry;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Orchestration;

/// <summary>
/// Activities executed by the <see cref="CertificateDistributionOrchestrator"/>: building
/// the runtime <see cref="DistributionContext"/> from the current Key Vault certificate,
/// listing registered targets, and invoking the distributor for a single target.
/// </summary>
public partial class DistributionActivities(
    KeyVaultRegistry keyVaultRegistry,
    IDistributionTargetRegistry registry,
    IEnumerable<ICertificateDistributor> distributors,
    ComplianceReportingService complianceReportingService,
    ILogger<DistributionActivities> logger)
{
    /// <summary>
    /// Reads the latest and previous versions of the named certificate from Key Vault
    /// and returns a fully populated <see cref="DistributionContext"/>. Called once per
    /// orchestration.
    /// </summary>
    [Function(nameof(BuildDistributionContext))]
    public async Task<DistributionContext> BuildDistributionContext([ActivityTrigger] BuildDistributionContextInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var vault = keyVaultRegistry.Find(input.VaultName ?? keyVaultRegistry.Home.Name)
            ?? throw new InvalidOperationException($"Key Vault '{input.VaultName}' is not configured for this bot.");
        var certificateClient = keyVaultRegistry.GetClients(vault.Name).Certificates;

        var certificate = (await certificateClient.GetCertificateAsync(input.CertificateName)).Value;
        var thumbprint = FormatThumbprint(certificate.Properties.X509Thumbprint);

        string? previousThumbprint = null;
        DateTimeOffset? previousCreatedOn = null;
        await foreach (var version in certificateClient.GetPropertiesOfCertificateVersionsAsync(input.CertificateName))
        {
            if (version.Version == certificate.Properties.Version)
            {
                continue;
            }

            if (previousCreatedOn is null || (version.CreatedOn is not null && version.CreatedOn > previousCreatedOn))
            {
                previousCreatedOn = version.CreatedOn;
                previousThumbprint = FormatThumbprint(version.X509Thumbprint);
            }
        }

        return new DistributionContext
        {
            CertificateName = certificate.Name,
            VaultName = vault.Name,
            KeyVaultUri = vault.VaultBaseUrl,
            KeyVaultResourceId = vault.ResourceId,
            KeyVaultCertificateId = certificate.Id,
            KeyVaultSecretId = certificate.SecretId,
            CertificateVersion = certificate.Properties.Version,
            Thumbprint = thumbprint,
            PreviousThumbprint = previousThumbprint,
            NotBeforeUtc = certificate.Properties.NotBefore ?? DateTimeOffset.MinValue,
            NotAfterUtc = certificate.Properties.ExpiresOn ?? DateTimeOffset.MaxValue,
            DnsNames = ExtractDnsNames(certificate.Cer),
            CorrelationId = input.CorrelationId
        };
    }

    /// <summary>Returns the enabled distribution registrations for the certificate in the given vault.</summary>
    [Function(nameof(GetEnabledTargets))]
    public async Task<IReadOnlyList<DistributionTarget>> GetEnabledTargets([ActivityTrigger] VaultCertificateRef target)
    {
        ArgumentNullException.ThrowIfNull(target);

        var all = await registry.GetForCertificateAsync(target.VaultName, target.CertificateName);
        return all.Where(t => t.Enabled).ToArray();
    }

    private static string FormatThumbprint(byte[]? thumbprint)
        => thumbprint is null ? string.Empty : Convert.ToHexString(thumbprint);

    private static IReadOnlyList<string> ExtractDnsNames(byte[]? cer)
    {
        if (cer is null || cer.Length == 0)
        {
            return [];
        }

        using var cert = X509CertificateLoader.LoadCertificate(cer);
        var names = new List<string>();

        foreach (var extension in cert.Extensions)
        {
            if (extension is X509SubjectAlternativeNameExtension san)
            {
                names.AddRange(san.EnumerateDnsNames());
            }
        }

        if (names.Count == 0 && !string.IsNullOrEmpty(cert.Subject))
        {
            var cn = ExtractCommonName(cert.Subject);
            if (!string.IsNullOrEmpty(cn))
            {
                names.Add(cn);
            }
        }

        return names;
    }

    private static string? ExtractCommonName(string subject)
    {
        foreach (var part in subject.Split(','))
        {
            var trimmed = part.Trim();
            if (trimmed.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed[3..];
            }
        }

        return null;
    }

    [LoggerMessage(LogLevel.Information, "Distribution started. CertificateName: {CertificateName}. TargetType: {TargetType}. TargetId: {TargetId}")]
    private static partial void LogDistributionStarted(ILogger logger, string certificateName, string targetType, string targetId);

    [LoggerMessage(LogLevel.Information, "Distribution succeeded. TargetId: {TargetId}. DurationMs: {DurationMs}")]
    private static partial void LogDistributionSucceeded(ILogger logger, string targetId, double durationMs);

    [LoggerMessage(LogLevel.Information, "Distribution skipped. TargetId: {TargetId}. Reason: {Reason}")]
    private static partial void LogDistributionSkipped(ILogger logger, string targetId, string reason);

    [LoggerMessage(LogLevel.Warning, "Distribution failed. TargetId: {TargetId}. Error: {Error}")]
    private static partial void LogDistributionFailed(ILogger logger, string targetId, string error);

    [LoggerMessage(LogLevel.Error, "Distributor threw. TargetId: {TargetId}")]
    private static partial void LogDistributionThrew(ILogger logger, Exception exception, string targetId);

    [LoggerMessage(LogLevel.Warning, "Failed to persist last-run status onto the target registry. TargetId: {TargetId}")]
    private static partial void LogStatusPersistFailed(ILogger logger, Exception exception, string targetId);

    [LoggerMessage(LogLevel.Information, "Skipped persisting last-run status — the target was deleted while this distribution was in flight. TargetId: {TargetId}")]
    private static partial void LogStatusPersistSkippedTargetGone(ILogger logger, string targetId);

    [LoggerMessage(LogLevel.Warning, "Gave up waiting for a long-running distribution to finish. TargetId: {TargetId}. DeadlineUtc: {DeadlineUtc}")]
    private static partial void LogDistributionTimedOut(ILogger logger, string targetId, DateTimeOffset deadlineUtc);
}
