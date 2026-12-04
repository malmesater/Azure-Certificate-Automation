using AutoCert.Acme;
using AutoCert.App.Acme;
using AutoCert.App.Extensions;
using AutoCert.App.Infrastructure;
using AutoCert.App.Models;
using AutoCert.App.Options;
using AutoCert.App.Services;

using Azure.Security.KeyVault.Certificates;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Options;

namespace AutoCert.App.Functions.Orchestration;

public class CertificateActivities(
    AcmeClientFactory acmeClientFactory,
    KeyVaultRegistry keyVaultRegistry,
    CertificateOperationService certificateOperationService,
    ComplianceReportingService complianceReportingService,
    IOptions<AutoCertOptions> options)
{
    private readonly AutoCertOptions _options = options.Value;

    // How long to wait before checking the ACME renewal information (ARI) again when it cannot be used right now.
    private static readonly TimeSpan s_renewalInfoCheckInterval = TimeSpan.FromHours(6);

    [Function(nameof(EvaluateCertificateRenewal))]
    public async Task<CertificateRenewalEvaluation> EvaluateCertificateRenewal([ActivityTrigger] VaultCertificateRef target)
    {
        ArgumentNullException.ThrowIfNull(target);

        var certificateClient = keyVaultRegistry.GetClients(target.VaultName).Certificates;
        var certificateName = target.CertificateName;

        var now = DateTimeOffset.UtcNow;
        KeyVaultCertificateWithPolicy certificate;

        try
        {
            certificate = await certificateClient.GetCertificateAsync(certificateName);
        }
        catch (Azure.RequestFailedException ex) when (ex.Status == 404)
        {
            return new CertificateRenewalEvaluation
            {
                IsActive = false,
                ShouldRenew = false,
                NextCheck = now,
                Reason = "Certificate was not found."
            };
        }

        var properties = certificate.Properties;

        if (properties.Enabled == false)
        {
            return new CertificateRenewalEvaluation
            {
                IsActive = false,
                ShouldRenew = false,
                NextCheck = now,
                Reason = "Certificate is disabled."
            };
        }

        if (!properties.IsRotationEnabled())
        {
            return new CertificateRenewalEvaluation
            {
                IsActive = true,
                ShouldRenew = false,
                NextCheck = now.AddDays(1),
                Reason = "Automatic rotation is disabled for this certificate."
            };
        }

        if (!properties.IsIssuedByAutoCert() || !properties.IsSameEndpoint(_options.RequireEndpoint()))
        {
            return new CertificateRenewalEvaluation
            {
                IsActive = false,
                ShouldRenew = false,
                NextCheck = now,
                Reason = "Certificate is not managed by this AutoCert endpoint."
            };
        }

        if (properties.TryGetCertificateId(out var certificateId))
        {
            AcmeClientContext acmeContext;

            try
            {
                acmeContext = await acmeClientFactory.CreateClientAsync(properties.GetAcmeAccountId());
            }
            catch (AcmeProtocolException ex)
            {
                throw ex.ToActivityException();
            }

            if (acmeContext.Directory.RenewalInfo is not null)
            {
                try
                {
                    var renewalInfo = await acmeContext.Client.GetRenewalInfoAsync(certificateId);
                    var suggestedWindow = renewalInfo.Resource.SuggestedWindow;

                    var ariEvaluation = new CertificateRenewalEvaluation
                    {
                        IsActive = true,
                        ShouldRenew = suggestedWindow.Start <= now,
                        NextCheck = SelectNextCheck(now, suggestedWindow.Start, suggestedWindow.End, renewalInfo.RetryAfter),
                        Reason = "Renewal is scheduled within the certificate authority's suggested renewal window."
                    };

                    await PublishEvaluationEventAsync(certificateName, properties.ExpiresOn, now, ariEvaluation);

                    return ariEvaluation;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Fall back to local scheduling below and check renewalInfo again later.
                    var fallbackEvaluation = new CertificateRenewalEvaluation
                    {
                        IsActive = true,
                        ShouldRenew = CertificateRenewalScheduleEvaluator.ShouldRenew(properties.NotBefore, properties.CreatedOn, properties.ExpiresOn, _options.RenewBeforeExpiry, now),
                        NextCheck = now.Add(s_renewalInfoCheckInterval),
                        Reason = "Renewal information is temporarily unavailable. Using the configured schedule and rechecking soon."
                    };

                    await PublishEvaluationEventAsync(certificateName, properties.ExpiresOn, now, fallbackEvaluation);

                    return fallbackEvaluation;
                }
            }
        }

        var evaluation = new CertificateRenewalEvaluation
        {
            IsActive = true,
            ShouldRenew = CertificateRenewalScheduleEvaluator.ShouldRenew(properties.NotBefore, properties.CreatedOn, properties.ExpiresOn, _options.RenewBeforeExpiry, now),
            NextCheck = now.AddDays(1),
            Reason = "Renewal is scheduled based on the configured renewal threshold."
        };

        await PublishEvaluationEventAsync(certificateName, properties.ExpiresOn, now, evaluation);

        return evaluation;
    }

    /// <summary>
    /// Publishes a compliance event for a renewal evaluation once ownership of the certificate has
    /// been confirmed (every caller of this method is past the "not managed by this endpoint"
    /// check in <see cref="EvaluateCertificateRenewal"/> above). <see cref="ComplianceEvent.WithinSlaWindow"/>
    /// is only meaningful when a renewal was actually triggered — it records whether that happened
    /// while the certificate was still valid, rather than after it had already expired.
    /// </summary>
    private Task PublishEvaluationEventAsync(string certificateName, DateTimeOffset? expiresOn, DateTimeOffset now, CertificateRenewalEvaluation evaluation) =>
        complianceReportingService.PublishAsync(new ComplianceEvent
        {
            TimeGenerated = now,
            EventType = "CertificateEvaluated",
            ResourceType = "Certificate",
            ResourceName = certificateName,
            Outcome = evaluation.ShouldRenew ? "Renewing" : "Scheduled",
            ExpiresOnUtc = expiresOn,
            WithinSlaWindow = evaluation.ShouldRenew ? expiresOn > now : null
        });

    [Function(nameof(GetCertificatePolicy))]
    public async Task<CertificatePolicyItem> GetCertificatePolicy([ActivityTrigger] VaultCertificateRef target)
    {
        ArgumentNullException.ThrowIfNull(target);

        try
        {
            return await certificateOperationService.GetCertificatePolicyAsync(target.VaultName, target.CertificateName);
        }
        catch (Azure.RequestFailedException ex) when (ex.Status == 404)
        {
            // The certificate was deleted after renewal evaluation. Surface this as a precondition failure
            // so the scheduler can stop instead of treating it as a retriable renewal error.
            throw new PreconditionException("Certificate was not found.", ex);
        }
    }

    private static DateTimeOffset SelectNextCheck(DateTimeOffset now, DateTimeOffset suggestedWindowStart, DateTimeOffset suggestedWindowEnd, TimeSpan? retryAfter)
    {
        return CertificateRenewalScheduleEvaluator.SelectNextCheck(now, suggestedWindowStart, suggestedWindowEnd, retryAfter, s_renewalInfoCheckInterval);
    }
}
