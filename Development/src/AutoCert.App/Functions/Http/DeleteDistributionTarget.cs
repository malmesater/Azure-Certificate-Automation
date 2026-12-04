using AutoCert.App.Services;
using AutoCert.Distribution.Registry;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Http;

public partial class DeleteDistributionTarget(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    DistributionRegistrationService registrationService,
    ILogger<DeleteDistributionTarget> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(DeleteDistributionTarget)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "delete", Route = "api/distribution/targets/{certificateName}/{id}")] HttpRequest req,
        string certificateName,
        string id)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.HasManageDistributionTargetsRole(User))
        {
            return Forbid();
        }

        // Same "same response shape as not found" reasoning as UpdateDistributionTarget (Phase 40
        // Part 2) — a scoped-out caller can't distinguish "doesn't exist" from "not your scope."
        var existing = await registrationService.GetAsync(certificateName, id, req.HttpContext.RequestAborted);

        if (existing is null || !appRoleService.CanAccessScope(User, existing.Scope))
        {
            return NotFound();
        }

        var deleted = await registrationService.UnregisterAsync(certificateName, id, req.HttpContext.RequestAborted);

        if (!deleted)
        {
            return NotFound();
        }

        LogTargetDeleted(logger, certificateName, id);
        return NoContent();
    }

    [LoggerMessage(LogLevel.Information, "Distribution target deleted. CertificateName: {CertificateName}. Id: {Id}")]
    private static partial void LogTargetDeleted(ILogger logger, string certificateName, string id);
}
