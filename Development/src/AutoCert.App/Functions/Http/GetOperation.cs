using AutoCert.App.Services;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Http;

public partial class GetOperation(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    ILogger<GetOperation> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(GetOperation)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "api/operations/{instanceId}")] HttpRequest req,
        string instanceId,
        [DurableClient] DurableTaskClient starter)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.CanReadOperations(User))
        {
            return Forbid();
        }

        var metadata = await starter.GetInstanceAsync(instanceId, getInputsAndOutputs: true);

        if (metadata is null)
        {
            LogInstanceStateNotFound(logger, instanceId);

            return BadRequest();
        }

        return metadata.RuntimeStatus switch
        {
            OrchestrationRuntimeStatus.Failed => FailureProblem(metadata.FailureDetails),
            OrchestrationRuntimeStatus.Running or OrchestrationRuntimeStatus.Pending => AcceptedAtFunction($"{nameof(GetOperation)}_{nameof(HttpStart)}", new { instanceId }, null),
            _ => Ok()
        };
    }

    /// <summary>
    /// Maps a failed orchestration's failure details onto a problem response for the web client.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A <see cref="PreconditionException"/> anywhere in the failure chain is a configuration
    /// problem the caller can actually act on — no ACME account, no endpoint, no contact e-mail —
    /// rather than a server fault, so it answers 400 instead of 500. The same
    /// <c>IsCausedBy</c> check <c>CertificateRenewalSchedulerOrchestrator</c> already uses to
    /// recognise them.
    /// </para>
    /// <para>
    /// <c>detail</c> is never left empty. The web client renders <c>detail</c> first and falls back
    /// to the ProblemDetails <c>title</c> (<c>"An error occurred while processing your request."</c>
    /// for a 500) — so an orchestration that failed without a usable error message used to surface
    /// as nothing but that generic sentence, with the real cause only visible in Application
    /// Insights.
    /// </para>
    /// </remarks>
    private IActionResult FailureProblem(TaskFailureDetails? failureDetails)
    {
        var isPrecondition = failureDetails?.IsCausedBy<PreconditionException>() ?? false;
        var message = failureDetails?.ErrorMessage;

        return Problem(
            detail: string.IsNullOrWhiteSpace(message)
                ? "The operation failed without reporting a reason. Check the application logs for details."
                : message,
            statusCode: isPrecondition ? StatusCodes.Status400BadRequest : StatusCodes.Status500InternalServerError,
            type: failureDetails?.ErrorType);
    }

    [LoggerMessage(LogLevel.Information, "Instance state lookup returned no result. InstanceId: {InstanceId}")]
    private static partial void LogInstanceStateNotFound(ILogger logger, string instanceId);
}
