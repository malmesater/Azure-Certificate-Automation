using AutoCert.App.Services;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace AutoCert.App.Functions.Http;

// Any signed-in caller may ask: the running version is already in the footer, and whether a newer
// release exists is public information. The answer is cached by UpdateCheckService, so a page load
// does not reach the release source every time.
public class GetVersion(IHttpContextAccessor httpContextAccessor, UpdateCheckService updateCheckService) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(GetVersion)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "api/version")] HttpRequest req)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        return Ok(await updateCheckService.GetVersionInfoAsync(req.HttpContext.RequestAborted));
    }
}
