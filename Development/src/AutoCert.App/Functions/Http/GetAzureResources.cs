using AutoCert.App.Services;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Http;

/// <summary>Lists the Azure resources of one target type the bot's identity can see, for the web UI's automation resource pick-list. See <see cref="AzureResourceQueryService"/>.</summary>
public partial class GetAzureResources(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    AzureResourceQueryService resourceQueryService,
    ILogger<GetAzureResources> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(GetAzureResources)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "api/azure-resources")] HttpRequest req)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        // Only useful while adding or editing an automation, so the same role that allows that.
        if (!appRoleService.HasManageDistributionTargetsRole(User))
        {
            return Forbid();
        }

        var resourceType = AzureResourceQueryService.ResolveResourceType(req.Query["type"].ToString(), req.Query["platform"].ToString());

        if (resourceType is null)
        {
            return BadRequest($"Unknown target type '{req.Query["type"]}'.");
        }

        var output = await resourceQueryService.ListAsync(resourceType, req.HttpContext.RequestAborted);

        LogResourcesRetrieved(logger, resourceType, output.Count);

        return Ok(output);
    }

    [LoggerMessage(LogLevel.Information, "Azure resource list retrieved. Type: {ResourceType}, Count: {Count}")]
    private static partial void LogResourcesRetrieved(ILogger logger, string resourceType, int count);
}
