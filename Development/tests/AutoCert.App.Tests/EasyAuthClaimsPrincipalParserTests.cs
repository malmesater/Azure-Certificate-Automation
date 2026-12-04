using System.Text;

using AutoCert.App.Infrastructure;
using AutoCert.App.Options;
using AutoCert.App.Services;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class EasyAuthClaimsPrincipalParserTests
{
    [Fact]
    public void Parse_WithNullOrWhitespaceHeader_ReturnsNull()
    {
        Assert.Null(EasyAuthClaimsPrincipalParser.Parse(null));
        Assert.Null(EasyAuthClaimsPrincipalParser.Parse(string.Empty));
        Assert.Null(EasyAuthClaimsPrincipalParser.Parse("   "));
    }

    [Fact]
    public void Parse_WithInvalidBase64_ReturnsNullRatherThanThrowing()
    {
        Assert.Null(EasyAuthClaimsPrincipalParser.Parse("not-valid-base64!!!"));
    }

    [Fact]
    public void Parse_WithValidBase64ButInvalidJson_ReturnsNullRatherThanThrowing()
    {
        var header = Convert.ToBase64String(Encoding.UTF8.GetBytes("{ this is not json"));

        Assert.Null(EasyAuthClaimsPrincipalParser.Parse(header));
    }

    [Fact]
    public void Parse_WithNoClaimsArray_ReturnsNull()
    {
        var header = EncodeClientPrincipal("""{ "auth_typ": "aad" }""");

        Assert.Null(EasyAuthClaimsPrincipalParser.Parse(header));
    }

    [Fact]
    public void Parse_WithEmptyClaimsArray_ReturnsNull()
    {
        var header = EncodeClientPrincipal("""{ "auth_typ": "aad", "claims": [] }""");

        Assert.Null(EasyAuthClaimsPrincipalParser.Parse(header));
    }

    [Fact]
    public void Parse_WithRealisticEasyAuthPayload_ProducesAnAuthenticatedPrincipal()
    {
        var header = EncodeClientPrincipal(RealisticPayloadJson);

        var principal = EasyAuthClaimsPrincipalParser.Parse(header);

        Assert.NotNull(principal);
        Assert.True(principal.Identity?.IsAuthenticated);
        Assert.Equal("aad", principal.Identity!.AuthenticationType);
    }

    [Fact]
    public void Parse_WithRealisticEasyAuthPayload_PreservesRoleClaimsWithLiteralRolesType()
    {
        // Services/AppRoleService.cs checks claim.Type == "roles" verbatim (not ClaimTypes.Role) —
        // this is the exact assertion that proves the isolated-worker gap this parser exists to
        // close is actually closed, not just plausible.
        var header = EncodeClientPrincipal(RealisticPayloadJson);

        var principal = EasyAuthClaimsPrincipalParser.Parse(header);

        var roleClaims = principal!.Claims.Where(c => c.Type == "roles").Select(c => c.Value).ToList();
        Assert.Contains("AutoCert.CertificateContributor", roleClaims);
        Assert.Contains("AutoCert.Admin", roleClaims);
        Assert.DoesNotContain("AutoCert.EntraIDContributor", roleClaims);
    }

    [Fact]
    public void Parse_WithRealisticEasyAuthPayload_IntegratesWithAppRoleService()
    {
        // End-to-end proof: a header shaped exactly like the one Easy Auth injects, decoded by
        // this parser, correctly drives AppRoleService's actual authorization decisions — the
        // integration point Phase 20 step 4 needed verified before Easy Auth could be trusted.
        var header = EncodeClientPrincipal(RealisticPayloadJson);
        var principal = EasyAuthClaimsPrincipalParser.Parse(header)!;

        var appRoleService = new AppRoleService(Microsoft.Extensions.Options.Options.Create(new AutoCertOptions
        {
            RequireAppRoles = true,
            VaultBaseUrl = "https://vault.example.net/",
            SelfResourceId = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-example/providers/Microsoft.Web/sites/func-example"
        }));

        // Admin (formerly ManageSettings) is a full-access superset, so this principal — holding
        // both CertificateContributor and Admin — passes every capability check, not just settings.
        Assert.True(appRoleService.HasIssueCertificateRole(principal));
        Assert.True(appRoleService.HasAdminRole(principal));
        Assert.True(appRoleService.HasRevokeCertificateRole(principal));
        Assert.True(appRoleService.HasManageDistributionTargetsRole(principal));
        Assert.True(appRoleService.HasManageEntraCredentialsRole(principal));
    }

    [Fact]
    public void Parse_WithNoAuthTyp_FallsBackToAzureAppServiceAuthenticationType()
    {
        var header = EncodeClientPrincipal("""{ "claims": [ { "typ": "roles", "val": "AutoCert.IssueCertificate" } ] }""");

        var principal = EasyAuthClaimsPrincipalParser.Parse(header);

        Assert.Equal("AzureAppService", principal!.Identity!.AuthenticationType);
    }

    [Fact]
    public void Parse_SkipsClaimsMissingTypOrVal()
    {
        var header = EncodeClientPrincipal("""
            {
              "auth_typ": "aad",
              "claims": [
                { "typ": "roles", "val": "AutoCert.IssueCertificate" },
                { "typ": null, "val": "should-be-skipped" },
                { "typ": "sub" }
              ]
            }
            """);

        var principal = EasyAuthClaimsPrincipalParser.Parse(header);

        Assert.Single(principal!.Claims);
        Assert.Equal("AutoCert.IssueCertificate", principal.Claims.Single().Value);
    }

    private const string RealisticPayloadJson = """
        {
          "auth_typ": "aad",
          "name_typ": "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name",
          "role_typ": "roles",
          "claims": [
            { "typ": "aud", "val": "00001111-2222-3333-4444-555566667777" },
            { "typ": "iss", "val": "https://login.microsoftonline.com/00000000-0000-0000-0000-000000000000/v2.0" },
            { "typ": "http://schemas.microsoft.com/identity/claims/objectidentifier", "val": "aaaa1111-bbbb-2222-cccc-3333dddd4444" },
            { "typ": "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name", "val": "jane.doe@example.com" },
            { "typ": "roles", "val": "AutoCert.CertificateContributor" },
            { "typ": "roles", "val": "AutoCert.Admin" }
          ]
        }
        """;

    private static string EncodeClientPrincipal(string json) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
}
