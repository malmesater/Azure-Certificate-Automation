using AutoCert.App.Functions.Orchestration;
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

public partial class UpdateDistributionTarget(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    DistributionRegistrationService registrationService,
    DistributionAutoStartService autoStart,
    ILogger<UpdateDistributionTarget> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(UpdateDistributionTarget)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "put", Route = "api/distribution/targets/{certificateName}/{id}")] HttpRequest req,
        string certificateName,
        string id,
        [FromBody] DistributionTargetUpdate update,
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

        if (update is null)
        {
            return BadRequest(new { error = "Request body is required." });
        }

        // Checked against the EXISTING target's scope, not the incoming update — a scoped-out
        // caller gets NotFound, the same response shape as "doesn't exist", rather than a
        // different error that would confirm the target's existence to them (Phase 40 Part 2).
        var existing = await registrationService.GetAsync(certificateName, id, req.HttpContext.RequestAborted);

        if (existing is null || !appRoleService.CanAccessScope(User, existing.Scope))
        {
            return NotFound();
        }

        // Also checked against the NEW scope the caller is trying to set — otherwise a caller
        // could reassign a target they can reach into a scope they don't belong to, handing it to
        // (or taking it from) a team they have no access to.
        if (!appRoleService.CanAccessScope(User, update.Scope))
        {
            return Forbid();
        }

        DistributionTarget? target;
        try
        {
            target = await registrationService.UpdateAsync(certificateName, id, update, req.HttpContext.RequestAborted);
        }
        catch (ArgumentException ex)
        {
            LogUpdateRejected(logger, ex, certificateName, id);
            return BadRequest(new { error = ex.Message });
        }

        if (target is null)
        {
            return NotFound();
        }

        LogTargetUpdated(logger, certificateName, id);

        // An edit that changes what is pushed where (a service ticked afterwards, another site or
        // path, the resource itself, or switching the automation back on) takes effect now, the same
        // way adding a target does — not at the next renewal, which can be months away. Edits to
        // owners, tags or scope don't push anything.
        if (await autoStart.ShouldDistributeAfterEditAsync(existing, target, req.HttpContext.RequestAborted).ConfigureAwait(false))
        {
            await starter.ScheduleNewOrchestrationInstanceAsync(
                nameof(CertificateDistributionOrchestrator.DistributeCertificate),
                new DistributeCertificateInput(target.CertificateName, target.VaultName));

            LogAutoDistributionTriggered(logger, target.CertificateName, target.Id);
        }

        return Ok(target);
    }

    [LoggerMessage(LogLevel.Information, "Distribution target updated. CertificateName: {CertificateName}. Id: {Id}")]
    private static partial void LogTargetUpdated(ILogger logger, string certificateName, string id);

    [LoggerMessage(LogLevel.Information, "Automatic distribution triggered by an edit to a target. CertificateName: {CertificateName}. Id: {Id}")]
    private static partial void LogAutoDistributionTriggered(ILogger logger, string certificateName, string id);

    [LoggerMessage(LogLevel.Warning, "Distribution target update rejected. CertificateName: {CertificateName}. Id: {Id}")]
    private static partial void LogUpdateRejected(ILogger logger, Exception exception, string certificateName, string id);
}
