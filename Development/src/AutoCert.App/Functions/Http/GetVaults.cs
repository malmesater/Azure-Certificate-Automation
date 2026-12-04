using AutoCert.App.Infrastructure;
using AutoCert.App.Services;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Http;

/// <summary>Lists every Key Vault this bot fully manages certificates in — the home vault first, then every entry from settings/default.settings.json's managedKeyVaults — for the web UI's vault selector.</summary>
public partial class GetVaults(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    KeyVaultRegistry keyVaultRegistry,
    ILogger<GetVaults> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(GetVaults)}_{nameof(HttpStart)}")]
    public IActionResult HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "api/vaults")] HttpRequest req)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.CanReadCertificates(User))
        {
            return Forbid();
        }

        var output = keyVaultRegistry.GetAll().Select(vault => vault.Name).ToArray();

        LogVaultsRetrieved(logger, output.Length);

        return Ok(output);
    }

    [LoggerMessage(LogLevel.Information, "Vault list retrieved. Count: {Count}")]
    private static partial void LogVaultsRetrieved(ILogger logger, int count);
}
