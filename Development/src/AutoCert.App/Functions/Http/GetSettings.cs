using AutoCert.App.Models;
using AutoCert.App.Services;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Http;

public partial class GetSettings(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    AppSettingsService appSettingsService,
    ILogger<GetSettings> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(GetSettings)}_{nameof(HttpStart)}")]
    public IActionResult HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "api/settings")] HttpRequest req)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.CanReadSettings(User))
        {
            return Forbid();
        }

        var response = new GetSettingsResponse
        {
            Catalog = appSettingsService.GetCatalog(),
            Current = appSettingsService.GetSnapshot()
        };

        LogSettingsRetrieved(logger, response.Current.ConfiguredDnsProviders.Count);

        return Ok(response);
    }

    [LoggerMessage(LogLevel.Information, "Settings retrieved. ConfiguredDnsProviderCount: {ConfiguredDnsProviderCount}")]
    private static partial void LogSettingsRetrieved(ILogger logger, int configuredDnsProviderCount);
}
