namespace AutoCert.App.Infrastructure;

// Whether App Service Authentication ("Easy Auth") is actually configured in front of this app —
// the platform sets WEBSITE_AUTH_ENABLED the moment it's turned on. Mirrors
// Functions.Worker.Extensions.HttpApi's own IsAuthenticationEnabled check (exposed to every
// HttpFunctionBase-derived function, see StaticPage.cs), duplicated here because
// EasyAuthClaimsPrincipalMiddleware runs before any HttpFunctionBase instance exists and that
// package's equivalent (FunctionEnvironment) is internal to it.
internal static class AppServiceAuthentication
{
    private const string WebsiteAuthEnabledVariableName = "WEBSITE_AUTH_ENABLED";

    public static bool IsEnabled =>
        bool.TryParse(Environment.GetEnvironmentVariable(WebsiteAuthEnabledVariableName), out var result) && result;
}
