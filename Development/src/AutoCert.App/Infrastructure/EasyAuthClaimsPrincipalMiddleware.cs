using System.Security.Claims;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;

namespace AutoCert.App.Infrastructure;

// Populates HttpContext.User from App Service Authentication's ("Easy Auth") X-MS-CLIENT-PRINCIPAL
// header. The isolated Functions worker — unlike the retired in-process model — does not do this
// on its own even with the ASP.NET Core HTTP integration (Functions.Worker.Extensions.HttpApi)
// wired up: that package gives every function a real HttpContext, but nothing populates its User
// unless something explicitly reads the header Easy Auth injects. Registered unconditionally in
// Program.cs; a no-op whenever Easy Auth isn't actually configured (AppServiceAuthentication.IsEnabled
// false) — on that path the header is client-supplied and therefore untrustworthy (SEC-01), not
// merely absent, so it must be ignored rather than trusted.
public sealed class EasyAuthClaimsPrincipalMiddleware : IFunctionsWorkerMiddleware
{
    private const string ClientPrincipalHeaderName = "X-MS-CLIENT-PRINCIPAL";

    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        // Null for non-HTTP-triggered invocations (timers, Event Grid, orchestrations) — those
        // never carry Easy Auth headers, so there is nothing to do.
        var httpContext = context.GetHttpContext();

        if (httpContext is not null && httpContext.User.Identity?.IsAuthenticated != true)
        {
            var principal = ResolvePrincipal(AppServiceAuthentication.IsEnabled, httpContext.Request.Headers[ClientPrincipalHeaderName]);

            if (principal is not null)
            {
                httpContext.User = principal;
            }
        }

        await next(context);
    }

    // isAuthenticationEnabled is passed in (rather than read here) so the trust gate itself is
    // testable without a live WEBSITE_AUTH_ENABLED environment or a FunctionContext.
    internal static ClaimsPrincipal? ResolvePrincipal(bool isAuthenticationEnabled, string? headerValue) =>
        isAuthenticationEnabled ? EasyAuthClaimsPrincipalParser.Parse(headerValue) : null;
}
