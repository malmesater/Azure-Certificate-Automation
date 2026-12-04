namespace AutoCert.App.Options;

// Maps one Entra ID security group to a short scope name (Phase 40 Part 2) — e.g. group
// "11111111-2222-3333-4444-555555555555" -> scope "contoso". Several groups can map to the same
// scope name (nested/duplicate group grants); a scope with no group mapped to it simply can never
// be granted to anyone, same as a distribution target tagged with an unconfigured scope name.
public class ScopeGroupOptions
{
    // GUID for a group added via the Settings UI; namespacing is otherwise the same convention as
    // AcmeAccountOptions.Id/EmailRecipientGroup.Id.
    public required string Id { get; set; }

    public required string ScopeName { get; set; }

    // Entra ID object id of the security group. Compared against the "groups" claims Easy Auth
    // surfaces on the caller's ClaimsPrincipal (see AppRoleService.GetCallerScopes) — requires
    // groupMembershipClaims: "SecurityGroup" on the app registration (Deployment/Pre-install.ps1
    // sets this unconditionally since Phase 40 Part 1, so it's already in place for any deployment
    // that's run that script, whether or not scope groups are ever configured here).
    public required string EntraGroupObjectId { get; set; }

    // Optional cached display name, captured at configuration time so the Settings page doesn't
    // need a live Graph lookup just to show which group an entry refers to.
    public string? DisplayName { get; set; }
}
