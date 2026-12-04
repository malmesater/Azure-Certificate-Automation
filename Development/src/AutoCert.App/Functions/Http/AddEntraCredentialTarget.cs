using AutoCert.App.Services;
using AutoCert.Entra;
using AutoCert.Entra.Registry;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

using FromBodyAttribute = Microsoft.Azure.Functions.Worker.Http.FromBodyAttribute;

namespace AutoCert.App.Functions.Http;

public partial class AddEntraCredentialTarget(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    EntraCredentialRegistrationService registrationService,
    ILogger<AddEntraCredentialTarget> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(AddEntraCredentialTarget)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "api/entra/credentials")] HttpRequest req,
        [FromBody] EntraCredentialRegistration registration)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.HasManageEntraCredentialsRole(User))
        {
            return Forbid();
        }

        if (registration is null)
        {
            return BadRequest(new { error = "Request body is required." });
        }

        if (!appRoleService.CanAccessScope(User, registration.Scope))
        {
            return Forbid();
        }

        EntraCredentialTarget target;
        try
        {
            target = await registrationService.RegisterAsync(registration, req.HttpContext.RequestAborted);
        }
        catch (ArgumentException ex)
        {
            LogRegistrationRejected(logger, ex, registration.ObjectId ?? "(null)");
            return BadRequest(new { error = ex.Message });
        }

        LogTargetRegistered(logger, target.ObjectId, target.Kind, target.Id);

        return Created($"api/entra/credentials/{target.ObjectId}/{target.Id}", target);
    }

    [LoggerMessage(LogLevel.Warning, "Entra credential registration rejected. ObjectId: {ObjectId}")]
    private static partial void LogRegistrationRejected(ILogger logger, Exception exception, string objectId);

    [LoggerMessage(LogLevel.Information, "Entra credential target registered. ObjectId: {ObjectId}. Kind: {Kind}. Id: {Id}")]
    private static partial void LogTargetRegistered(ILogger logger, string objectId, EntraCredentialKind kind, string id);
}
