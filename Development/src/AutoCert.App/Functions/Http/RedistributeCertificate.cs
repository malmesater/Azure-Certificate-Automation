using AutoCert.App.Functions.Orchestration;
using AutoCert.App.Services;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Http;

/// <summary>
/// Re-pushes the certificate's <b>currently issued</b> Key Vault version to every enabled
/// distribution target, without requesting a new certificate from the ACME CA. Lets a
/// distribution/RBAC problem be iterated on directly instead of burning an ACME issuance (and
/// its rate limit) on every retry.
/// </summary>
public partial class RedistributeCertificate(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    ILogger<RedistributeCertificate> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(RedistributeCertificate)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "api/certificates/{certificateName}/redistribute")] HttpRequest req,
        string certificateName,
        [DurableClient] DurableTaskClient starter)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.HasManageDistributionTargetsRole(User))
        {
            return Forbid();
        }

        var instanceId = await starter.ScheduleNewOrchestrationInstanceAsync(
            nameof(CertificateDistributionOrchestrator.DistributeCertificate),
            new DistributeCertificateInput(certificateName));

        LogRedistributionStarted(logger, certificateName, instanceId);

        return AcceptedAtFunction($"{nameof(GetOperation)}_{nameof(GetOperation.HttpStart)}", new { instanceId }, null);
    }

    [LoggerMessage(LogLevel.Information, "Certificate redistribution started. CertificateName: {CertificateName}. InstanceId: {InstanceId}")]
    private static partial void LogRedistributionStarted(ILogger logger, string certificateName, string instanceId);
}
