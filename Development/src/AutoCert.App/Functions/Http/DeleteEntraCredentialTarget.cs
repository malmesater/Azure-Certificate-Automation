using AutoCert.App.Services;
using AutoCert.Entra.Registry;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Http;

public partial class DeleteEntraCredentialTarget(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    EntraCredentialRegistrationService registrationService,
    ILogger<DeleteEntraCredentialTarget> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(DeleteEntraCredentialTarget)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "delete", Route = "api/entra/credentials/{objectId}/{id}")] HttpRequest req,
        string objectId,
        string id)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.HasManageEntraCredentialsRole(User))
        {
            return Forbid();
        }

        // Same "same response shape as not found" reasoning as UpdateEntraCredentialTarget
        // (Phase 40 Part 2).
        var existing = await registrationService.GetAsync(objectId, id, req.HttpContext.RequestAborted);

        if (existing is null || !appRoleService.CanAccessScope(User, existing.Scope))
        {
            return NotFound();
        }

        var deleted = await registrationService.UnregisterAsync(objectId, id, req.HttpContext.RequestAborted);

        if (!deleted)
        {
            return NotFound();
        }

        LogTargetDeleted(logger, objectId, id);
        return NoContent();
    }

    [LoggerMessage(LogLevel.Information, "Entra credential target deleted. ObjectId: {ObjectId}. Id: {Id}")]
    private static partial void LogTargetDeleted(ILogger logger, string objectId, string id);
}
