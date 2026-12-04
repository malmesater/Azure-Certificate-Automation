using System.Security.Claims;

using AutoCert.App.Options;
using AutoCert.App.Services;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class AppRoleServiceTests
{
    [Fact]
    public void HasRoles_WhenAppRolesAreNotRequired_ReturnsTrue()
    {
        var service = CreateService(requireAppRoles: false);
        var principal = CreatePrincipal();

        Assert.True(service.HasIssueCertificateRole(principal));
        Assert.True(service.HasRevokeCertificateRole(principal));
    }

    [Theory]
    [InlineData("AutoCert.CertificateContributor")]
    [InlineData("AutoCert.DistributionContributor")]
    [InlineData("AutoCert.Admin")]
    public void HasIssueCertificateRole_WithACertificateOrAdminRole_ReturnsTrue(string role)
    {
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(new Claim("roles", role));

        Assert.True(service.HasIssueCertificateRole(principal));
    }

    [Theory]
    [InlineData("AutoCert.Reader")]
    [InlineData("AutoCert.EntraIDContributor")]
    public void HasIssueCertificateRole_WithReaderOrEntraIDContributorOnly_ReturnsFalse(string role)
    {
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(new Claim("roles", role));

        Assert.False(service.HasIssueCertificateRole(principal));
    }

    [Theory]
    [InlineData("AutoCert.CertificateContributor")]
    [InlineData("AutoCert.Admin")]
    public void HasRevokeCertificateRole_WithCertificateContributorOrAdmin_ReturnsTrue(string role)
    {
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(new Claim("roles", role));

        Assert.True(service.HasRevokeCertificateRole(principal));
    }

    [Fact]
    public void HasRevokeCertificateRole_WithDistributionContributorOnly_ReturnsFalse()
    {
        // The role explicitly must be able to issue/renew but NOT revoke.
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(new Claim("roles", "AutoCert.DistributionContributor"));

        Assert.True(service.HasIssueCertificateRole(principal));
        Assert.False(service.HasRevokeCertificateRole(principal));
    }

    [Fact]
    public void HasRoles_WithDifferentClaimType_ReturnsFalse()
    {
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(new Claim(ClaimTypes.Role, "AutoCert.CertificateContributor"));

        Assert.False(service.HasIssueCertificateRole(principal));
    }

    [Fact]
    public void HasReadRole_WithReaderRole_ReturnsTrue()
    {
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(new Claim("roles", "AutoCert.Reader"));

        Assert.True(service.HasReadRole(principal));
        Assert.False(service.HasIssueCertificateRole(principal));
    }

    [Fact]
    public void HasAdminRole_GrantsEveryCapability()
    {
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(new Claim("roles", "AutoCert.Admin"));

        Assert.True(service.HasAdminRole(principal));
        Assert.True(service.HasIssueCertificateRole(principal));
        Assert.True(service.HasRevokeCertificateRole(principal));
        Assert.True(service.HasManageDistributionTargetsRole(principal));
        Assert.True(service.HasManageEntraCredentialsRole(principal));
        Assert.True(service.CanReadCertificates(principal));
        Assert.True(service.CanReadDistributionTargets(principal));
        Assert.True(service.CanReadEntraDirectory(principal));
        Assert.True(service.CanReadSettings(principal));
    }

    [Fact]
    public void CanReadCertificates_WithNoRelevantRole_ReturnsFalse()
    {
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal();

        Assert.False(service.CanReadCertificates(principal));
    }

    [Theory]
    [InlineData("AutoCert.Reader")]
    [InlineData("AutoCert.CertificateContributor")]
    [InlineData("AutoCert.DistributionContributor")]
    [InlineData("AutoCert.EntraIDContributor")]
    [InlineData("AutoCert.Admin")]
    public void CanReadCertificates_WithAnyOfTheFiveRoles_ReturnsTrue(string role)
    {
        // EntraIDContributor grants certificate read ("certificate reader and manage EntraID
        // Apps") even though it grants no certificate write capability at all.
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(new Claim("roles", role));

        Assert.True(service.CanReadCertificates(principal));
    }

    [Theory]
    [InlineData("AutoCert.Reader")]
    [InlineData("AutoCert.DistributionContributor")]
    [InlineData("AutoCert.Admin")]
    public void CanReadDistributionTargets_WithReaderDistributionContributorOrAdmin_ReturnsTrue(string role)
    {
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(new Claim("roles", role));

        Assert.True(service.CanReadDistributionTargets(principal));
    }

    [Theory]
    [InlineData("AutoCert.CertificateContributor")]
    [InlineData("AutoCert.EntraIDContributor")]
    public void CanReadDistributionTargets_WithCertificateContributorOrEntraIDContributor_ReturnsFalse(string role)
    {
        // "If you have CertificateContributor you only see the certificates" — distribution
        // targets stay out of view for both of these.
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(new Claim("roles", role));

        Assert.False(service.CanReadDistributionTargets(principal));
    }

    [Theory]
    [InlineData("AutoCert.Reader")]
    [InlineData("AutoCert.EntraIDContributor")]
    [InlineData("AutoCert.Admin")]
    public void CanReadEntraDirectory_WithReaderEntraIDContributorOrAdmin_ReturnsTrue(string role)
    {
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(new Claim("roles", role));

        Assert.True(service.CanReadEntraDirectory(principal));
    }

    [Theory]
    [InlineData("AutoCert.Reader")]
    [InlineData("AutoCert.Admin")]
    public void CanReadSettings_WithReaderOrAdmin_ReturnsTrue(string role)
    {
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(new Claim("roles", role));

        Assert.True(service.CanReadSettings(principal));
    }

    [Theory]
    [InlineData("AutoCert.CertificateContributor")]
    [InlineData("AutoCert.DistributionContributor")]
    [InlineData("AutoCert.EntraIDContributor")]
    public void CanReadSettings_WithoutReaderOrAdmin_ReturnsFalse(string role)
    {
        // "If you can change the automation's settings, you are an admin" — nobody else sees
        // Settings at all, not even read-only.
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(new Claim("roles", role));

        Assert.False(service.CanReadSettings(principal));
    }

    [Theory]
    [InlineData("AutoCert.Reader")]
    [InlineData("AutoCert.CertificateContributor")]
    [InlineData("AutoCert.DistributionContributor")]
    [InlineData("AutoCert.EntraIDContributor")]
    [InlineData("AutoCert.Admin")]
    public void CanReadOperations_WithAnyOfTheFiveRoles_ReturnsTrue(string role)
    {
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(new Claim("roles", role));

        Assert.True(service.CanReadOperations(principal));
    }

    [Fact]
    public void GetCapabilities_ForCertificateContributor_MatchesTheMatrix()
    {
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(new Claim("roles", "AutoCert.CertificateContributor"));

        var capabilities = service.GetCapabilities(principal);

        Assert.True(capabilities.CanReadCertificates);
        Assert.True(capabilities.CanIssueCertificate);
        Assert.True(capabilities.CanRevokeCertificate);
        Assert.False(capabilities.CanReadDistributionTargets);
        Assert.False(capabilities.CanManageDistributionTargets);
        Assert.False(capabilities.CanReadEntraDirectory);
        Assert.False(capabilities.CanManageEntraCredentials);
        Assert.False(capabilities.CanReadSettings);
        Assert.False(capabilities.IsAdmin);
    }

    [Fact]
    public void GetCapabilities_ForDistributionContributor_CanIssueButNotRevoke()
    {
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(new Claim("roles", "AutoCert.DistributionContributor"));

        var capabilities = service.GetCapabilities(principal);

        Assert.True(capabilities.CanIssueCertificate);
        Assert.False(capabilities.CanRevokeCertificate);
        Assert.True(capabilities.CanReadDistributionTargets);
        Assert.True(capabilities.CanManageDistributionTargets);
        Assert.False(capabilities.CanReadEntraDirectory);
    }

    [Fact]
    public void GetCapabilities_ForReaderPlusEntraIDContributor_SeesEverythingButManagesOnlyEntra()
    {
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(
            new Claim("roles", "AutoCert.Reader"),
            new Claim("roles", "AutoCert.EntraIDContributor"));

        var capabilities = service.GetCapabilities(principal);

        Assert.True(capabilities.CanReadCertificates);
        Assert.True(capabilities.CanReadDistributionTargets);
        Assert.True(capabilities.CanReadEntraDirectory);
        Assert.True(capabilities.CanReadSettings);
        Assert.True(capabilities.CanManageEntraCredentials);
        Assert.False(capabilities.CanIssueCertificate);
        Assert.False(capabilities.CanRevokeCertificate);
        Assert.False(capabilities.CanManageDistributionTargets);
        Assert.False(capabilities.IsAdmin);
    }

    [Fact]
    public void CanAccessScope_WithNoScopeGroupsConfigured_ReturnsTrueRegardlessOfResourceScope()
    {
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal();

        Assert.True(service.CanAccessScope(principal, "contoso"));
        Assert.True(service.CanAccessScope(principal, null));
    }

    [Fact]
    public void CanAccessScope_WithScopeGroupsConfigured_UnscopedResourceIsAlwaysAccessible()
    {
        var service = CreateService(requireAppRoles: true, scopeGroups: [
            new ScopeGroupOptions { Id = "1", ScopeName = "contoso", EntraGroupObjectId = "11111111-1111-1111-1111-111111111111" }
        ]);
        var principal = CreatePrincipal();

        Assert.True(service.CanAccessScope(principal, null));
    }

    [Fact]
    public void CanAccessScope_WithMatchingGroupClaim_ReturnsTrue()
    {
        var service = CreateService(requireAppRoles: true, scopeGroups: [
            new ScopeGroupOptions { Id = "1", ScopeName = "contoso", EntraGroupObjectId = "11111111-1111-1111-1111-111111111111" }
        ]);
        var principal = CreatePrincipal(new Claim("groups", "11111111-1111-1111-1111-111111111111"));

        Assert.True(service.CanAccessScope(principal, "contoso"));
        Assert.True(service.CanAccessScope(principal, "Contoso"));
    }

    [Fact]
    public void CanAccessScope_WithNonMatchingGroupClaim_ReturnsFalse()
    {
        var service = CreateService(requireAppRoles: true, scopeGroups: [
            new ScopeGroupOptions { Id = "1", ScopeName = "contoso", EntraGroupObjectId = "11111111-1111-1111-1111-111111111111" }
        ]);
        var principal = CreatePrincipal(new Claim("groups", "22222222-2222-2222-2222-222222222222"));

        Assert.False(service.CanAccessScope(principal, "contoso"));
    }

    [Fact]
    public void GetCallerScopes_MapsMultipleGroupsToTheirScopeNames()
    {
        var service = CreateService(requireAppRoles: true, scopeGroups: [
            new ScopeGroupOptions { Id = "1", ScopeName = "contoso", EntraGroupObjectId = "11111111-1111-1111-1111-111111111111" },
            new ScopeGroupOptions { Id = "2", ScopeName = "fabrikam", EntraGroupObjectId = "22222222-2222-2222-2222-222222222222" }
        ]);
        var principal = CreatePrincipal(
            new Claim("groups", "11111111-1111-1111-1111-111111111111"),
            new Claim("groups", "33333333-3333-3333-3333-333333333333"));

        var scopes = service.GetCallerScopes(principal);

        Assert.Single(scopes);
        Assert.Contains("contoso", scopes);
    }

    [Fact]
    public void GetCapabilities_AssignableScopes_AreTheCallersScopesSortedAndDeduplicated()
    {
        var service = CreateService(requireAppRoles: true, scopeGroups: [
            new ScopeGroupOptions { Id = "1", ScopeName = "fabrikam", EntraGroupObjectId = "11111111-1111-1111-1111-111111111111" },
            new ScopeGroupOptions { Id = "2", ScopeName = "contoso", EntraGroupObjectId = "22222222-2222-2222-2222-222222222222" },
            new ScopeGroupOptions { Id = "3", ScopeName = "contoso", EntraGroupObjectId = "33333333-3333-3333-3333-333333333333" },
            new ScopeGroupOptions { Id = "4", ScopeName = "northwind", EntraGroupObjectId = "44444444-4444-4444-4444-444444444444" }
        ]);
        var principal = CreatePrincipal(
            new Claim("roles", "AutoCert.DistributionContributor"),
            new Claim("groups", "11111111-1111-1111-1111-111111111111"),
            new Claim("groups", "22222222-2222-2222-2222-222222222222"),
            new Claim("groups", "33333333-3333-3333-3333-333333333333"));

        var capabilities = service.GetCapabilities(principal);

        Assert.Equal(["contoso", "fabrikam"], capabilities.AssignableScopes);
    }

    [Fact]
    public void GetCapabilities_AssignableScopes_IsEmptyWithoutScopeGroups()
    {
        var service = CreateService(requireAppRoles: true);
        var principal = CreatePrincipal(
            new Claim("roles", "AutoCert.DistributionContributor"),
            new Claim("groups", "11111111-1111-1111-1111-111111111111"));

        Assert.Empty(service.GetCapabilities(principal).AssignableScopes);
    }

    private static AppRoleService CreateService(bool requireAppRoles, IReadOnlyList<ScopeGroupOptions>? scopeGroups = null)
    {
        return new AppRoleService(Microsoft.Extensions.Options.Options.Create(new AutoCertOptions
        {
            RequireAppRoles = requireAppRoles,
            ScopeGroups = scopeGroups ?? [],
            VaultBaseUrl = "https://vault.example.net/",
            Contacts = "admin@example.com",
            Endpoint = new Uri("https://acme.example.net/directory"),
            SelfResourceId = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-example/providers/Microsoft.Web/sites/func-example"
        }));
    }

    private static ClaimsPrincipal CreatePrincipal(params Claim[] claims)
    {
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "Test"));
    }
}
