using AutoCert.App.Models;
using AutoCert.App.Notifications;
using AutoCert.App.Services;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

using FromBodyAttribute = Microsoft.Azure.Functions.Worker.Http.FromBodyAttribute;

namespace AutoCert.App.Functions.Http;

/// <summary>The Settings page's "Send test" button: one real message through a saved notification target.</summary>
public class SendNotificationTest(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    NotificationTestService notificationTestService) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(SendNotificationTest)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "api/notifications/test")] HttpRequest req,
        [FromBody] NotificationTestRequest request)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        // Same bar as changing the settings it tests: a test creates a real ticket, e-mail or chat message.
        if (!appRoleService.HasAdminRole(User))
        {
            return Forbid();
        }

        return Ok(await notificationTestService.TestAsync(request, req.HttpContext.RequestAborted));
    }
}
