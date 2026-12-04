using System.Text.Json;

using AutoCert.App.Functions.Orchestration;
using AutoCert.App.Models;
using AutoCert.App.Services;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Http;

public partial class GetCertificateRenewals(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    CertificateQueryService certificateQueryService,
    ILogger<GetCertificateRenewals> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(GetCertificateRenewals)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "api/renewals")] HttpRequest req,
        [DurableClient] DurableTaskClient starter)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.CanReadCertificates(User))
        {
            return Forbid();
        }

        var certificates = await certificateQueryService.GetRenewalTargetsAsync(req.HttpContext.RequestAborted);

        var output = await Task.WhenAll(certificates.Select(async certificate =>
        {
            var schedule = await GetRenewalSchedule(starter, new VaultCertificateRef(certificate.VaultName, certificate.Name), req.HttpContext.RequestAborted);

            return CreateRenewalItem(certificate, schedule);
        }));

        LogCertificateRenewalsRetrieved(logger, output.Length);

        return Ok(output);
    }

    private static async Task<CertificateRenewalScheduleSnapshot?> GetRenewalSchedule(DurableTaskClient starter, VaultCertificateRef target, CancellationToken cancellationToken)
    {
        var instanceId = CertificateRenewalSchedulerOrchestrator.GetInstanceId(target);

        var metadata = await starter.GetInstanceAsync(instanceId, getInputsAndOutputs: true, cancellationToken);

        if (metadata is null)
        {
            return null;
        }

        return new CertificateRenewalScheduleSnapshot(
            ReadSchedulerStatus(metadata),
            metadata.RuntimeStatus,
            metadata.FailureDetails?.ErrorMessage,
            metadata.LastUpdatedAt);
    }

    private static CertificateRenewalItem CreateRenewalItem(CertificateRenewalTarget certificate, CertificateRenewalScheduleSnapshot? schedule)
    {
        var state = CertificateRenewalStateEvaluator.GetRenewalState(certificate, schedule);

        return new CertificateRenewalItem
        {
            VaultName = certificate.VaultName,
            CertificateName = certificate.Name,
            Status = state.Status,
            StatusKind = state.StatusKind,
            Message = state.Message,
            NextCheck = state.NextCheck,
            LastCheckedAt = state.LastCheckedAt
        };
    }

    private static CertificateRenewalSchedulerStatus? ReadSchedulerStatus(OrchestrationMetadata metadata)
    {
        if (metadata.SerializedCustomStatus is null)
        {
            return null;
        }

        try
        {
            return metadata.ReadCustomStatusAs<CertificateRenewalSchedulerStatus>();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [LoggerMessage(LogLevel.Information, "Certificate renewals retrieved. Count: {Count}")]
    private static partial void LogCertificateRenewalsRetrieved(ILogger logger, int count);
}
