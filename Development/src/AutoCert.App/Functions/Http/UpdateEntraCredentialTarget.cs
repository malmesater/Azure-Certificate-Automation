using AutoCert.App.Services;
using AutoCert.Entra.Registry;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

using FromBodyAttribute = Microsoft.Azure.Functions.Worker.Http.FromBodyAttribute;

namespace AutoCert.App.Functions.Http;

public partial class UpdateEntraCredentialTarget(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    EntraCredentialRegistrationService registrationService,
    ILogger<UpdateEntraCredentialTarget> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(UpdateEntraCredentialTarget)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "put", Route = "api/entra/credentials/{objectId}/{id}")] HttpRequest req,
        string objectId,
        string id,
        [FromBody] EntraCredentialUpdate update)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.HasManageEntraCredentialsRole(User))
        {
            return Forbid();
        }

        if (update is null)
        {
            return BadRequest(new { error = "Request body is required." });
        }

        // Checked against the EXISTING target's scope, not the incoming update — a scoped-out
        // caller gets NotFound, the same response shape as "doesn't exist" (Phase 40 Part 2).
        var existing = await registrationService.GetAsync(objectId, id, req.HttpContext.RequestAborted);

        if (existing is null || !appRoleService.CanAccessScope(User, existing.Scope))
        {
            return NotFound();
        }

        // Also checked against the NEW scope the caller is trying to set — otherwise a caller
        // could reassign a target they can reach into a scope they don't belong to.
        if (!appRoleService.CanAccessScope(User, update.Scope))
        {
            return Forbid();
        }

        var target = await registrationService.UpdateAsync(objectId, id, update, req.HttpContext.RequestAborted);

        if (target is null)
        {
            return NotFound();
        }

        LogTargetUpdated(logger, objectId, id);
        return Ok(target);
    }

    [LoggerMessage(LogLevel.Information, "Entra credential target updated. ObjectId: {ObjectId}. Id: {Id}")]
    private static partial void LogTargetUpdated(ILogger logger, string objectId, string id);
}
