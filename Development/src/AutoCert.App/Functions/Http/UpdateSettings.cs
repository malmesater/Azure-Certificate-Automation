using AutoCert.App.Models;
using AutoCert.App.Services;

using Azure;
using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

using FromBodyAttribute = Microsoft.Azure.Functions.Worker.Http.FromBodyAttribute;

namespace AutoCert.App.Functions.Http;

public partial class UpdateSettings(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    AppSettingsService appSettingsService,
    ILogger<UpdateSettings> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(UpdateSettings)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "put", Route = "api/settings")] HttpRequest req,
        [FromBody] UpdateSettingsRequest request)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.HasAdminRole(User))
        {
            return Forbid();
        }

        try
        {
            await appSettingsService.UpdateAsync(request, req.HttpContext.RequestAborted);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (RequestFailedException ex)
        {
            // Azure refused the write to the Function App's own settings (a name it does not allow,
            // a missing role, a conflicting change). Say so, rather than letting it surface as an
            // opaque HTTP 500 whose reason is only in the logs.
            LogSettingsUpdateRejected(logger, ex, ex.Status);

            return StatusCode(StatusCodes.Status502BadGateway, new { message = ArmErrorMessage.Describe(ex) });
        }

        LogSettingsUpdated(logger, request.DnsProviderType ?? "(none)");

        return Accepted(new
        {
            message = request.RestartService
                ? "Settings saved. The app is restarting to apply the new configuration."
                : "Settings saved. Restart the app to apply the new configuration."
        });
    }

    [LoggerMessage(LogLevel.Warning, "Azure rejected the settings update. Status: {Status}")]
    private static partial void LogSettingsUpdateRejected(ILogger logger, Exception exception, int status);

    [LoggerMessage(LogLevel.Information, "Settings updated. DnsProviderType: {DnsProviderType}")]
    private static partial void LogSettingsUpdated(ILogger logger, string dnsProviderType);
}
