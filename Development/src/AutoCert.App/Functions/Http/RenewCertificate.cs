using AutoCert.App.Functions.Orchestration;
using AutoCert.App.Infrastructure;
using AutoCert.App.Models;
using AutoCert.App.Services;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Http;

public partial class RenewCertificate(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    CertificateOperationService certificateOperationService,
    KeyVaultRegistry keyVaultRegistry,
    ILogger<RenewCertificate> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(RenewCertificate)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "api/certificates/{certificateName}/renew")] HttpRequest req,
        string certificateName,
        [DurableClient] DurableTaskClient starter)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.HasIssueCertificateRole(User))
        {
            return Forbid();
        }

        // No vault selector on this route yet (roadmap Phase 43 Part D) — manual renewal only reaches
        // certificates in the home vault; a certificate in a managed vault still renews automatically
        // via the daily timer, just not through this manual trigger until the route gains a vault segment.
        var certificatePolicyItem = await certificateOperationService.GetCertificatePolicyAsync(keyVaultRegistry.Home.Name, certificateName, req.HttpContext.RequestAborted);

        // Manual renewal must also work after the AutoCert account has changed. In that case, the
        // current account cannot use the ARI certificate identifier issued to the previous account.
        certificatePolicyItem.CertificateId = null;

        // Deterministic instance id so a double-click/duplicate submit (or a manual renewal
        // requested while an earlier manual one is still running) attaches to the already-running
        // issuance instead of racing a second one for the same certificate — see
        // CertificateIssuanceOrchestrator.GetInstanceId's remarks for why this matters (racing
        // issuances can merge a stale ACME order into Key Vault, corrupting the cert/key pairing).
        var instanceId = CertificateIssuanceOrchestrator.GetInstanceId(new VaultCertificateRef(keyVaultRegistry.Home.Name, certificateName));
        var existingInstance = await starter.GetInstanceAsync(instanceId, getInputsAndOutputs: false);

        if (!CertificateIssuanceOrchestrator.IsInFlight(existingInstance))
        {
            await starter.ScheduleNewOrchestrationInstanceAsync(
                nameof(CertificateIssuanceOrchestrator.IssueCertificate),
                certificatePolicyItem,
                new StartOrchestrationOptions { InstanceId = instanceId });
        }

        LogOrchestrationStarted(logger, certificateName, instanceId);

        return AcceptedAtFunction($"{nameof(GetOperation)}_{nameof(GetOperation.HttpStart)}", new { instanceId }, null);
    }

    [LoggerMessage(LogLevel.Information, "Certificate renewal orchestration started. CertificateName: {CertificateName}. InstanceId: {InstanceId}")]
    private static partial void LogOrchestrationStarted(ILogger logger, string certificateName, string instanceId);
}
