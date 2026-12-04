using System.Security.Cryptography;
using System.Text;

using AutoCert.App.Models;

using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Orchestration;

public partial class CertificateRenewalSchedulerOrchestrator
{
    public static string GetInstanceId(VaultCertificateRef target) =>
        Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes($"{target.VaultName}/{target.CertificateName}")));

    [Function(nameof(ScheduleCertificateRenewal))]
    public async Task ScheduleCertificateRenewal([OrchestrationTrigger] TaskOrchestrationContext context, VaultCertificateRef target)
    {
        var logger = context.CreateReplaySafeLogger<CertificateRenewalSchedulerOrchestrator>();

        SetSchedulerStatus(context, target, "Checking", null, "Automatic renewal status is being refreshed.");

        CertificateRenewalEvaluation evaluation;

        try
        {
            evaluation = await context.CallEvaluateCertificateRenewalAsync(target);
        }
        catch (Exception ex)
        {
            // Evaluation touches Key Vault, ACME account state, and the ACME directory. Treat those
            // failures as transient so a single outage does not stop the per-certificate scheduler.
            await ScheduleRenewalRetryAsync(context, target, logger, ex);
            return;
        }

        if (!evaluation.IsActive)
        {
            SetSchedulerStatus(context, target, "Stopped", null, evaluation.Reason);
            LogCertificateRenewalSchedulerStopped(logger, target.CertificateName, evaluation.Reason);
            return;
        }

        if (evaluation.ShouldRenew)
        {
            SetSchedulerStatus(context, target, "Renewing", null, "Automatic renewal is in progress.");

            CertificatePolicyItem certificatePolicyItem;

            try
            {
                certificatePolicyItem = await context.CallGetCertificatePolicyAsync(target);
            }
            catch (TaskFailedException ex) when (ex.FailureDetails.IsCausedBy<PreconditionException>())
            {
                // The certificate was deleted between evaluation and policy retrieval, so stop the scheduler
                // immediately instead of entering the retry loop.
                SetSchedulerStatus(context, target, "Stopped", null, "Certificate was not found.");
                LogCertificateRenewalSchedulerStopped(logger, target.CertificateName, "Certificate was not found.");
                return;
            }
            catch (Exception ex)
            {
                // Any other policy retrieval failure (e.g. transient Key Vault or network errors) should fall back
                // to the same retry path as a failed renewal rather than failing the orchestration outright.
                await ScheduleRenewalRetryAsync(context, target, logger, ex);
                return;
            }

            try
            {
                LogCertificateRenewalStarted(logger, target.CertificateName, evaluation.Reason);

                await context.CallSubOrchestratorAsync(
                    nameof(CertificateIssuanceOrchestrator.IssueCertificate),
                    certificatePolicyItem,
                    TaskOptions.FromRetryPolicy(_retryOptions));
            }
            catch (Exception ex)
            {
                await ScheduleRenewalRetryAsync(context, target, logger, ex);
                return;
            }

            context.ContinueAsNew(target);

            return;
        }

        LogCertificateRenewalScheduled(logger, target.CertificateName, evaluation.NextCheck, evaluation.Reason);

        SetSchedulerStatus(context, target, "Scheduled", evaluation.NextCheck, evaluation.Reason);

        await context.CreateTimer(evaluation.NextCheck.UtcDateTime, CancellationToken.None);

        context.ContinueAsNew(target);
    }

    private static readonly TimeSpan s_failedRenewalRetryInterval = TimeSpan.FromHours(6);

    private readonly RetryPolicy _retryOptions = new(2, TimeSpan.FromHours(3))
    {
        HandleFailure = taskFailureDetails => taskFailureDetails.IsCausedBy<RetriableOrchestratorException>()
    };

    private async Task ScheduleRenewalRetryAsync(TaskOrchestrationContext context, VaultCertificateRef target, ILogger logger, Exception exception)
    {
        LogCertificateRenewalFailed(logger, exception, target.CertificateName);

        var nextCheck = context.CurrentUtcDateTime.Add(s_failedRenewalRetryInterval);
        SetSchedulerStatus(context, target, "Retrying", nextCheck, "Automatic renewal failed. Retrying later.");

        await context.CreateTimer(nextCheck, CancellationToken.None);
        context.ContinueAsNew(target);
    }

    private static void SetSchedulerStatus(TaskOrchestrationContext context, VaultCertificateRef target, string state, DateTimeOffset? nextCheck, string reason)
    {
        context.SetCustomStatus(new CertificateRenewalSchedulerStatus
        {
            VaultName = target.VaultName,
            CertificateName = target.CertificateName,
            State = state,
            NextCheck = nextCheck,
            Reason = reason,
            UpdatedAt = context.CurrentUtcDateTime
        });
    }

    [LoggerMessage(LogLevel.Information, "Certificate renewal scheduler stopped. CertificateName: {CertificateName}. Reason: {Reason}")]
    private static partial void LogCertificateRenewalSchedulerStopped(ILogger logger, string certificateName, string reason);

    [LoggerMessage(LogLevel.Information, "Automatic certificate renewal started. CertificateName: {CertificateName}. Reason: {Reason}")]
    private static partial void LogCertificateRenewalStarted(ILogger logger, string certificateName, string reason);

    [LoggerMessage(LogLevel.Information, "Automatic certificate renewal scheduled. CertificateName: {CertificateName}. NextCheck: {NextCheck}. Reason: {Reason}")]
    private static partial void LogCertificateRenewalScheduled(ILogger logger, string certificateName, DateTimeOffset nextCheck, string reason);

    [LoggerMessage(LogLevel.Error, "Automatic certificate renewal failed. CertificateName: {CertificateName}")]
    private static partial void LogCertificateRenewalFailed(ILogger logger, Exception exception, string certificateName);
}
