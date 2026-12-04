using AutoCert.App.Services;
using AutoCert.Entra.Registry;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Http;

public partial class GetEntraCredentialTargets(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    EntraCredentialRegistrationService registrationService,
    ILogger<GetEntraCredentialTargets> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(GetEntraCredentialTargets)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "api/entra/credentials")] HttpRequest req)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.CanReadEntraDirectory(User))
        {
            return Forbid();
        }

        var objectId = req.Query["objectId"].ToString();
        var targets = await registrationService.ListAsync(
            string.IsNullOrWhiteSpace(objectId) ? null : objectId,
            req.HttpContext.RequestAborted);

        // Phase 40 Part 2: role check above decides whether the caller can read Entra credential
        // targets at all; this narrows the list to the ones their scope actually covers.
        var visibleTargets = targets.Where(target => appRoleService.CanAccessScope(User, target.Scope)).ToArray();

        LogTargetsListed(logger, visibleTargets.Length, objectId ?? "(all)");
        return Ok(visibleTargets);
    }

    [LoggerMessage(LogLevel.Information, "Entra credential targets listed. Count: {Count}. ObjectId: {ObjectId}")]
    private static partial void LogTargetsListed(ILogger logger, int count, string objectId);
}
