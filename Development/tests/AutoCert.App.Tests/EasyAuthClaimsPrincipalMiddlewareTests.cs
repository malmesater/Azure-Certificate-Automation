using System.Text;

using AutoCert.App.Infrastructure;

using Xunit;

namespace AutoCert.App.Tests;

// SEC-01 regression coverage: a forged X-MS-CLIENT-PRINCIPAL header must not authenticate anyone
// on a deployment where App Service Authentication isn't actually configured. ResolvePrincipal
// takes isAuthenticationEnabled as a parameter (rather than reading WEBSITE_AUTH_ENABLED itself)
// specifically so this gate is testable without mutating process-wide environment state.
public sealed class EasyAuthClaimsPrincipalMiddlewareTests
{
    [Fact]
    public void ResolvePrincipal_WithAuthenticationDisabled_IgnoresAWellFormedHandCraftedHeader()
    {
        var header = EncodeClientPrincipal("""
            { "auth_typ": "aad", "claims": [ { "typ": "roles", "val": "AutoCert.ManageSettings" } ] }
            """);

        var principal = EasyAuthClaimsPrincipalMiddleware.ResolvePrincipal(isAuthenticationEnabled: false, header);

        Assert.Null(principal);
    }

    [Fact]
    public void ResolvePrincipal_WithAuthenticationEnabled_ParsesAWellFormedHeader()
    {
        var header = EncodeClientPrincipal("""
            { "auth_typ": "aad", "claims": [ { "typ": "roles", "val": "AutoCert.ManageSettings" } ] }
            """);

        var principal = EasyAuthClaimsPrincipalMiddleware.ResolvePrincipal(isAuthenticationEnabled: true, header);

        Assert.NotNull(principal);
        Assert.True(principal.Identity?.IsAuthenticated);
    }

    [Fact]
    public void ResolvePrincipal_WithAuthenticationDisabled_IgnoresAMissingHeaderToo()
    {
        Assert.Null(EasyAuthClaimsPrincipalMiddleware.ResolvePrincipal(isAuthenticationEnabled: false, headerValue: null));
    }

    private static string EncodeClientPrincipal(string json) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
}
