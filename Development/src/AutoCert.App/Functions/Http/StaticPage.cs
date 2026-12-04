using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace AutoCert.App.Functions.Http;

public class StaticPage(IHttpContextAccessor httpContextAccessor) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(StaticPage)}_{nameof(Serve)}")]
    public IActionResult Serve(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "{*path}")] HttpRequest req)
    {
        // Deliberately does NOT also require User.Identity.IsAuthenticated the way every other
        // Functions/Http/*.cs endpoint does: the SPA shell (HTML/CSS/JS, no data, no secrets) must
        // be servable to a caller who has not signed in yet, because it's the shell's own JS
        // (api/client.ts) that notices a 401 from an *API* call and redirects the browser to
        // /.auth/login/aad. Requiring auth here too made that bootstrap impossible to ever trigger
        // — a fresh, unauthenticated browser could never get past this route to load the JS that
        // was supposed to send it to sign in (confirmed live, 2026-09-08). Still fails closed when
        // Easy Auth isn't configured at all (SEC-01) — an unconfigured standard deployment stays
        // fully unreachable, not just its API.
        if (!IsAuthenticationEnabled)
        {
            return Unauthorized();
        }

        try
        {
            return LocalStaticApp();
        }
        catch (TypeInitializationException)
        {
            // No wwwroot/ admin UI has been published alongside this app (not built yet).
            return NotFound();
        }
    }
}
