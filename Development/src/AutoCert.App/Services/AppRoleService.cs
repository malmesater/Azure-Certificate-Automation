using System.Security.Claims;

using AutoCert.App.Options;

using Microsoft.Extensions.Options;

namespace AutoCert.App.Services;

public class AppRoleService(IOptions<AutoCertOptions> options)
{
    // Role model redesign (2026-09-08): the six original 1:1 role-to-capability app roles were
    // reshaped around actual job functions at the user's request. Every method below KEEPS its
    // original name — each still describes a capability ("can issue a certificate"), not a
    // specific Entra role — because more than one role can now grant the same capability (e.g.
    // both CertificateContributor and DistributionContributor can issue). This kept ~20
    // Functions/Http/*.cs call sites unchanged; only the bodies here needed to change.
    private const string ReaderAppRole = "AutoCert.Reader";
    private const string CertificateContributorAppRole = "AutoCert.CertificateContributor";
    private const string DistributionContributorAppRole = "AutoCert.DistributionContributor";
    private const string AdminAppRole = "AutoCert.Admin";
    private const string EntraIDContributorAppRole = "AutoCert.EntraIDContributor";

    public bool HasReadRole(ClaimsPrincipal claimsPrincipal) =>
        !options.Value.RequireAppRoles || IsInAppRole(claimsPrincipal, ReaderAppRole);

    public bool HasCertificateContributorRole(ClaimsPrincipal claimsPrincipal) =>
        !options.Value.RequireAppRoles || IsInAppRole(claimsPrincipal, CertificateContributorAppRole);

    public bool HasDistributionContributorRole(ClaimsPrincipal claimsPrincipal) =>
        !options.Value.RequireAppRoles || IsInAppRole(claimsPrincipal, DistributionContributorAppRole);

    public bool HasAdminRole(ClaimsPrincipal claimsPrincipal) =>
        !options.Value.RequireAppRoles || IsInAppRole(claimsPrincipal, AdminAppRole);

    public bool HasEntraIDContributorRole(ClaimsPrincipal claimsPrincipal) =>
        !options.Value.RequireAppRoles || IsInAppRole(claimsPrincipal, EntraIDContributorAppRole);

    // IssueCertificate is granted by either "certificate person" role, plus Admin — a
    // DistributionContributor needs to issue/renew to actually get a cert onto their targets, but
    // must NOT be able to revoke (see HasRevokeCertificateRole below).
    public bool HasIssueCertificateRole(ClaimsPrincipal claimsPrincipal) =>
        HasCertificateContributorRole(claimsPrincipal) || HasDistributionContributorRole(claimsPrincipal) || HasAdminRole(claimsPrincipal);

    // Revoke is deliberately narrower than Issue: only CertificateContributor and Admin get it.
    public bool HasRevokeCertificateRole(ClaimsPrincipal claimsPrincipal) =>
        HasCertificateContributorRole(claimsPrincipal) || HasAdminRole(claimsPrincipal);

    public bool HasManageDistributionTargetsRole(ClaimsPrincipal claimsPrincipal) =>
        HasDistributionContributorRole(claimsPrincipal) || HasAdminRole(claimsPrincipal);

    public bool HasManageEntraCredentialsRole(ClaimsPrincipal claimsPrincipal) =>
        HasEntraIDContributorRole(claimsPrincipal) || HasAdminRole(claimsPrincipal);

    // A holder of a manage/write role already needs to see the resource it manages (e.g. the
    // Automation page lists distribution targets before letting you edit one) — Read is
    // additive for viewers, not a second requirement layered on top of an existing write role.
    // EntraIDContributor also gets certificate read ("certificate reader and manage EntraID
    // Apps") even though it grants no certificate write capability at all.
    public bool CanReadCertificates(ClaimsPrincipal claimsPrincipal) =>
        HasReadRole(claimsPrincipal) || HasIssueCertificateRole(claimsPrincipal) || HasRevokeCertificateRole(claimsPrincipal)
        || HasManageEntraCredentialsRole(claimsPrincipal);

    public bool CanReadDistributionTargets(ClaimsPrincipal claimsPrincipal) =>
        HasReadRole(claimsPrincipal) || HasManageDistributionTargetsRole(claimsPrincipal);

    public bool CanReadEntraDirectory(ClaimsPrincipal claimsPrincipal) =>
        HasReadRole(claimsPrincipal) || HasManageEntraCredentialsRole(claimsPrincipal);

    // Renamed from HasManageSettingsRole/CanReadSettings-via-ManageSettings: "if you can change
    // the automation's settings, you are an admin" — settings is now Admin-only (plus Reader for
    // view-only), not a role of its own.
    public bool CanReadSettings(ClaimsPrincipal claimsPrincipal) =>
        HasReadRole(claimsPrincipal) || HasAdminRole(claimsPrincipal);

    // GetOperation polls the durable orchestration behind every async write (issue/renew a
    // certificate, redistribute, rotate an Entra credential) — the same three roles that start
    // one of those orchestrations need to be able to poll its result, not just Read. This is a
    // coarser check than ideal (any certificate issuer can poll any instanceId, not just their
    // own); the backlog's ownership check on this endpoint is the intended follow-up (SEC-15).
    public bool CanReadOperations(ClaimsPrincipal claimsPrincipal) =>
        HasReadRole(claimsPrincipal)
        || HasIssueCertificateRole(claimsPrincipal)
        || HasManageDistributionTargetsRole(claimsPrincipal)
        || HasManageEntraCredentialsRole(claimsPrincipal);

    /// <summary>
    /// The caller's full capability set in one shape, for <c>GET /api/me</c> — the SPA uses this
    /// to decide which navigation sections to show, driven by the exact same checks the API
    /// itself enforces, rather than a second, separately-maintained rulebook.
    /// </summary>
    public Models.CallerCapabilities GetCapabilities(ClaimsPrincipal claimsPrincipal) => new()
    {
        CanReadCertificates = CanReadCertificates(claimsPrincipal),
        CanIssueCertificate = HasIssueCertificateRole(claimsPrincipal),
        CanRevokeCertificate = HasRevokeCertificateRole(claimsPrincipal),
        CanReadDistributionTargets = CanReadDistributionTargets(claimsPrincipal),
        CanManageDistributionTargets = HasManageDistributionTargetsRole(claimsPrincipal),
        CanReadEntraDirectory = CanReadEntraDirectory(claimsPrincipal),
        CanManageEntraCredentials = HasManageEntraCredentialsRole(claimsPrincipal),
        CanReadSettings = CanReadSettings(claimsPrincipal),
        IsAdmin = HasAdminRole(claimsPrincipal),
        AssignableScopes = GetCallerScopes(claimsPrincipal).Order(StringComparer.OrdinalIgnoreCase).ToArray(),
    };

    private static bool IsInAppRole(ClaimsPrincipal claimsPrincipal, string role) =>
        claimsPrincipal.Claims.Where(x => x.Type == "roles").Any(x => x.Value == role);

    // Phase 40 Part 2. Requires groupMembershipClaims: "SecurityGroup" on the app registration
    // (Deployment/Pre-install.ps1 sets this unconditionally since Part 1), which surfaces the
    // caller's Entra security-group object ids as ordinary "groups" claims — the same claims
    // pipeline "roles" already goes through above, no parser change needed. A caller in more than
    // ~150-200 groups gets a distributed claim instead of an inline one; this reads the inline
    // form only (a known limitation — see docs/setup/enterprise/README.md).
    private const string GroupsClaimType = "groups";

    /// <summary>
    /// The set of scope names the caller's group memberships map to, via the Settings page's
    /// configured scope groups. Empty when no scope groups are configured at all (the feature is
    /// entirely unused) or when the caller belongs to none of the configured groups.
    /// </summary>
    public IReadOnlySet<string> GetCallerScopes(ClaimsPrincipal claimsPrincipal)
    {
        var scopeGroups = options.Value.ScopeGroups;

        if (scopeGroups.Count == 0)
        {
            return new HashSet<string>();
        }

        var callerGroupIds = claimsPrincipal.Claims
            .Where(claim => claim.Type == GroupsClaimType)
            .Select(claim => claim.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (callerGroupIds.Count == 0)
        {
            return new HashSet<string>();
        }

        return scopeGroups
            .Where(group => callerGroupIds.Contains(group.EntraGroupObjectId))
            .Select(group => group.ScopeName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether the caller may see/manage a resource carrying <paramref name="resourceScope"/>.
    /// True when: no scope groups are configured at all (the feature is inert — a zero-config
    /// deployment behaves exactly as before this existed), the resource itself is unscoped (null —
    /// untagged resources stay visible to any role-holder rather than being retroactively hidden),
    /// or the caller's own scopes include it. This narrows an existing role check (<c>Has*Role</c>/
    /// <c>CanRead*</c>) — call both, this is not a replacement for the role check.
    /// </summary>
    public bool CanAccessScope(ClaimsPrincipal claimsPrincipal, string? resourceScope)
    {
        if (options.Value.ScopeGroups.Count == 0 || string.IsNullOrWhiteSpace(resourceScope))
        {
            return true;
        }

        return GetCallerScopes(claimsPrincipal).Contains(resourceScope);
    }
}
