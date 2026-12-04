using AutoCert.App.Functions.Orchestration;
using AutoCert.App.Infrastructure;
using AutoCert.App.Services;
using AutoCert.Distribution;
using AutoCert.Distribution.Registry;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging;

using FromBodyAttribute = Microsoft.Azure.Functions.Worker.Http.FromBodyAttribute;

namespace AutoCert.App.Functions.Http;

public partial class AddDistributionTarget(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    DistributionRegistrationService registrationService,
    KeyVaultRegistry keyVaultRegistry,
    DistributionAutoStartService autoStart,
    ILogger<AddDistributionTarget> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(AddDistributionTarget)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "api/distribution/targets")] HttpRequest req,
        [FromBody] DistributionTargetRegistration registration,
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

        if (registration is null)
        {
            return BadRequest(new { error = "Request body is required." });
        }

        // No vault selector in the web UI yet (roadmap Phase 43 Part D) — every target registered
        // through this endpoint targets the home vault's certificate until then.
        registration.VaultName ??= keyVaultRegistry.Home.Name;

        if (!appRoleService.CanAccessScope(User, registration.Scope))
        {
            return Forbid();
        }

        DistributionTarget target;
        try
        {
            target = await registrationService.RegisterAsync(registration, req.HttpContext.RequestAborted);
        }
        catch (DuplicateDistributionTargetException ex)
        {
            LogRegistrationRejected(logger, ex, registration.CertificateName ?? "(null)");
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
        catch (ArgumentException ex)
        {
            LogRegistrationRejected(logger, ex, registration.CertificateName ?? "(null)");
            return BadRequest(new { error = ex.Message });
        }

        LogTargetRegistered(logger, target.CertificateName, target.TargetType, target.Id);

        // If the certificate is already issued (as opposed to this target being registered
        // alongside a brand-new certificate, which the issuance orchestration will distribute to
        // on its own once issuance completes), push to it immediately instead of waiting for the
        // next renewal — unless this is a DNS-binding-aware target type (App Service, Front Door)
        // and every one of its DNS names is known to need a manual bind (a zone apex, or no
        // matching DNS zone), in which case attempting now would just be a doomed run; leave it
        // "Waiting" and let the user trigger it via Redistribute once they've bound the domain
        // themselves. Target types with no DNS-binding concept at all (e.g. Arc Linux) always
        // auto-distribute — see DistributionAutoStartService.ShouldAutoDistributeAsync.
        if (await autoStart.ShouldAutoDistributeAsync(target, req.HttpContext.RequestAborted).ConfigureAwait(false))
        {
            await starter.ScheduleNewOrchestrationInstanceAsync(
                nameof(CertificateDistributionOrchestrator.DistributeCertificate),
                new DistributeCertificateInput(target.CertificateName, target.VaultName));

            LogAutoDistributionTriggered(logger, target.CertificateName, target.Id);
        }

        return Created($"api/distribution/targets/{target.Id}", target);
    }

    [LoggerMessage(LogLevel.Information, "Distribution target registered. CertificateName: {CertificateName}. TargetType: {TargetType}. Id: {Id}")]
    private static partial void LogTargetRegistered(ILogger logger, string certificateName, string targetType, string id);

    [LoggerMessage(LogLevel.Warning, "Distribution target registration rejected. CertificateName: {CertificateName}")]
    private static partial void LogRegistrationRejected(ILogger logger, Exception exception, string certificateName);

    [LoggerMessage(LogLevel.Information, "Automatic distribution triggered for a newly registered target. CertificateName: {CertificateName}. Id: {Id}")]
    private static partial void LogAutoDistributionTriggered(ILogger logger, string certificateName, string id);
}
