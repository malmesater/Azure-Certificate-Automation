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

using FromBodyAttribute = Microsoft.Azure.Functions.Worker.Http.FromBodyAttribute;

namespace AutoCert.App.Functions.Http;

public partial class AddCertificate(IHttpContextAccessor httpContextAccessor, AppRoleService appRoleService, KeyVaultRegistry keyVaultRegistry, ILogger<AddCertificate> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(AddCertificate)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "api/certificates")] HttpRequest req,
        [FromBody] CertificatePolicyItem certificatePolicyItem,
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

        if (!TryValidateModel(certificatePolicyItem))
        {
            return ValidationProblem(ModelState);
        }

        // No vault selector in the web UI yet (roadmap Phase 43 Part D) — every brand-new certificate
        // is issued into the home vault until then. Renewals set VaultName explicitly instead (see
        // CertificateOperationService.GetCertificatePolicyAsync).
        certificatePolicyItem.VaultName ??= keyVaultRegistry.Home.Name;

        // Deterministic instance id so a double-click/duplicate submit attaches to the
        // already-running issuance instead of starting a second one for the same certificate — see
        // CertificateIssuanceOrchestrator.GetInstanceId's remarks for why this matters (racing
        // issuances can merge a stale ACME order into Key Vault, corrupting the cert/key pairing).
        var instanceId = CertificateIssuanceOrchestrator.GetInstanceId(new VaultCertificateRef(certificatePolicyItem.VaultName, certificatePolicyItem.CertificateName));
        var existingInstance = await starter.GetInstanceAsync(instanceId, getInputsAndOutputs: false);

        if (!CertificateIssuanceOrchestrator.IsInFlight(existingInstance))
        {
            // Function input comes from the request content.
            await starter.ScheduleNewOrchestrationInstanceAsync(
                nameof(CertificateIssuanceOrchestrator.IssueCertificate),
                certificatePolicyItem,
                new StartOrchestrationOptions { InstanceId = instanceId });
        }

        LogOrchestrationStarted(logger, certificatePolicyItem.CertificateName, instanceId);

        return AcceptedAtFunction($"{nameof(GetOperation)}_{nameof(GetOperation.HttpStart)}", new { instanceId }, null);
    }

    [LoggerMessage(LogLevel.Information, "Certificate issuance orchestration started. CertificateName: {CertificateName}. InstanceId: {InstanceId}")]
    private static partial void LogOrchestrationStarted(ILogger logger, string certificateName, string instanceId);
}
