using AutoCert.App.Functions.Orchestration;
using AutoCert.App.Services;
using AutoCert.Entra.Registry;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Http;

/// <summary>
/// Starts a Durable orchestration that force-adds a new secret for a single Entra credential
/// target right now (or reports a not-yet-implemented failure for certificate targets) and
/// mirrors the new value into Key Vault. The previous secret is left in place and cleaned up
/// automatically once its own grace period elapses — see
/// <see cref="Functions.Timer.RotateEntraCredentials"/> for the scheduled, due-date-driven
/// counterpart of this same orchestration.
/// </summary>
public partial class RotateEntraCredential(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    EntraCredentialRegistrationService registrationService,
    ILogger<RotateEntraCredential> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(RotateEntraCredential)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "api/entra/credentials/{objectId}/{id}/rotate")] HttpRequest req,
        string objectId,
        string id,
        [DurableClient] DurableTaskClient starter)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.HasManageEntraCredentialsRole(User))
        {
            return Forbid();
        }

        // Phase 40 Part 2: same "same response shape as not found" reasoning as the other
        // Entra credential endpoints.
        var existing = await registrationService.GetAsync(objectId, id, req.HttpContext.RequestAborted);

        if (existing is null || !appRoleService.CanAccessScope(User, existing.Scope))
        {
            return NotFound();
        }

        var instanceId = await starter.ScheduleNewOrchestrationInstanceAsync(
            nameof(EntraCredentialRotationOrchestrator.RotateCredential),
            new RotateCredentialInput(objectId, id, Force: true));

        LogRotationStarted(logger, objectId, id, instanceId);

        return AcceptedAtFunction($"{nameof(GetOperation)}_{nameof(GetOperation.HttpStart)}", new { instanceId }, null);
    }

    [LoggerMessage(LogLevel.Information, "Entra credential rotation started. ObjectId: {ObjectId}. Id: {Id}. InstanceId: {InstanceId}")]
    private static partial void LogRotationStarted(ILogger logger, string objectId, string id, string instanceId);
}
