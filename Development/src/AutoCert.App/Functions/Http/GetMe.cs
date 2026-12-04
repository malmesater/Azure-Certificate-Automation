using AutoCert.App.Services;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace AutoCert.App.Functions.Http;

public class GetMe(IHttpContextAccessor httpContextAccessor, AppRoleService appRoleService) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(GetMe)}_{nameof(HttpStart)}")]
    public IActionResult HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "api/me")] HttpRequest req)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        return Ok(appRoleService.GetCapabilities(User));
    }
}
