namespace AutoCert.Entra;

/// <summary>
/// Lightweight summary of one credential (secret or certificate) currently present on an
/// application/service principal, as returned by <see cref="IEntraDirectoryService"/>.
/// </summary>
public sealed record EntraCredentialSummary(string KeyId, EntraCredentialType Type, string? DisplayName, DateTimeOffset? StartDateTime, DateTimeOffset? EndDateTime);

/// <summary>
/// Lightweight summary of one Graph <c>owner</c> (a <c>User</c> or, occasionally, a
/// <c>servicePrincipal</c>) of an application/service principal object — the human/team
/// responsible for it, as configured in Entra ID itself. Distinct from
/// <see cref="EntraAppRegistrationSummary.IsOwnedByBot"/>, which tracks whether the bot's own
/// identity is one of these owners (required for write access) — this type is purely
/// informational, surfaced read-only in the web UI.
/// </summary>
public sealed record EntraOwnerSummary(string Id, string? DisplayName, string? Mail);

/// <summary>
/// Directory-listing summary of an <c>application</c> object (App Registration) — i.e. one this
/// tenant owns. Distinct from <see cref="EntraEnterpriseApplicationSummary"/>, which represents
/// service principals that have no local application object.
/// </summary>
public sealed record EntraAppRegistrationSummary(
    string ObjectId,
    string AppId,
    string DisplayName,
    bool IsOwnedByBot,
    bool IsAppProxy,
    IReadOnlyList<EntraCredentialSummary> Secrets,
    IReadOnlyList<EntraCredentialSummary> Certificates,
    bool IsSubTenant = false,
    string TenantName = "This tenant",
    IReadOnlyList<EntraOwnerSummary>? Owners = null)
{
    /// <summary>The object's owners in Entra ID, as configured there — see <see cref="EntraOwnerSummary"/>.</summary>
    public IReadOnlyList<EntraOwnerSummary> Owners { get; init; } = Owners ?? [];
}

/// <summary>
/// Directory-listing summary of a <c>servicePrincipal</c> object that has no corresponding local
/// <c>application</c> object in this tenant (multi-tenant apps other organizations shared in,
/// first-party Microsoft apps, legacy service principals, gallery apps, etc.).
/// </summary>
public sealed record EntraEnterpriseApplicationSummary(
    string ObjectId,
    string AppId,
    string DisplayName,
    bool IsOwnedByBot,
    EntraApplicationType ApplicationType,
    bool IsAppProxy,
    IReadOnlyList<EntraCredentialSummary> Secrets,
    IReadOnlyList<EntraCredentialSummary> Certificates,
    bool IsSubTenant = false,
    string TenantName = "This tenant",
    IReadOnlyList<EntraOwnerSummary>? Owners = null)
{
    /// <summary>The object's owners in Entra ID, as configured there — see <see cref="EntraOwnerSummary"/>.</summary>
    public IReadOnlyList<EntraOwnerSummary> Owners { get; init; } = Owners ?? [];
}

/// <summary>
/// Directory-listing summary of an object (either an App Registration or an Enterprise
/// Application — see <see cref="Kind"/>) that's published via Microsoft Entra application proxy,
/// as returned by the App Proxies page. Combines the fields shared by
/// <see cref="EntraAppRegistrationSummary"/> and <see cref="EntraEnterpriseApplicationSummary"/>
/// so the two kinds can be listed together in one flat, mixed-kind list.
/// </summary>
/// <param name="Certificates">
/// The App Proxy <b>custom domain</b> certificate
/// (<c>onPremisesPublishing.verifiedCustomDomainCertificatesMetadata</c>, Graph <c>beta</c> only)
/// — deliberately <b>not</b> the object's generic OAuth-client <c>keyCredentials</c> (see
/// <see cref="EntraAppRegistrationSummary.Certificates"/>), which is an unrelated credential
/// concept. Contains zero entries when the app has no application object (bare Enterprise
/// Application-kind entries never have this), or when it's published on the default
/// <c>*.msappproxy.net</c> domain rather than a verified custom domain (Microsoft's own
/// certificate covers the default domain, so there is nothing for the bot to manage), and
/// otherwise exactly one.
/// </param>
public sealed record EntraAppProxyApplicationSummary(
    EntraCredentialKind Kind,
    string ObjectId,
    string AppId,
    string DisplayName,
    bool IsOwnedByBot,
    IReadOnlyList<EntraCredentialSummary> Secrets,
    IReadOnlyList<EntraCredentialSummary> Certificates,
    bool IsSubTenant = false,
    string TenantName = "This tenant",
    IReadOnlyList<EntraOwnerSummary>? Owners = null)
{
    /// <summary>The object's owners in Entra ID, as configured there — see <see cref="EntraOwnerSummary"/>.</summary>
    public IReadOnlyList<EntraOwnerSummary> Owners { get; init; } = Owners ?? [];
}

/// <summary>
/// Storage-agnostic contract for talking to Microsoft Graph on behalf of the bot's own identity.
/// The default implementation (<c>AutoCert.App.Services.GraphEntraDirectoryService</c>)
/// wraps the Microsoft Graph SDK; kept as an interface here so the rest of the credential
/// rotation feature (registry, orchestrator, HTTP functions) has no direct dependency on Graph.
/// </summary>
/// <remarks>
/// Every write operation (<see cref="IEntraDirectoryService.EvaluateAndRotateAsync"/>) only succeeds when the bot's own
/// identity is an <c>Owner</c> of the target object in Entra ID — see
/// <c>Application.ReadWrite.OwnedBy</c> in docs/setup/entra-id/installation.md. The list operations are tenant-wide
/// reads and work regardless of ownership.
/// </remarks>
public interface IEntraDirectoryService
{
    /// <summary>Lists every <c>application</c> object (App Registration) in the tenant.</summary>
    Task<IReadOnlyList<EntraAppRegistrationSummary>> GetAppRegistrationsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists every <c>servicePrincipal</c> whose <c>appId</c> does not match any application
    /// object returned by <see cref="GetAppRegistrationsAsync"/> — i.e. Enterprise Applications
    /// with no locally-owned application counterpart.
    /// </summary>
    Task<IReadOnlyList<EntraEnterpriseApplicationSummary>> GetEnterpriseApplicationsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetches the App Proxy custom-domain certificate for an <c>application</c> object (Graph
    /// <c>beta</c> <c>onPremisesPublishing.verifiedCustomDomainCertificatesMetadata</c>), for
    /// display on the App Proxies page. Returns <see langword="null"/> when <paramref name="objectId"/>
    /// is not an application object (bare Enterprise Application-kind entries), when the app has
    /// no <c>onPremisesPublishing</c> configuration, when it's published on the default
    /// <c>*.msappproxy.net</c> domain rather than a verified custom domain, or when the read
    /// itself fails (e.g. the bot lacks access) — deliberately never throws, so one problematic
    /// object never breaks the whole App Proxies list.
    /// </summary>
    Task<EntraCredentialSummary?> GetAppProxyCertificateAsync(string objectId, bool isSubTenant, CancellationToken cancellationToken = default);

    /// <summary>
    /// Evaluates <paramref name="target"/> against its live state in Microsoft Graph and performs
    /// at most one action:
    /// <list type="bullet">
    /// <item>If a previous credential is pending removal (<see cref="EntraCredentialTarget.PendingRemovalKeyId"/>)
    /// and it's been more than 10 days since it expired, removes it and returns
    /// <see cref="EntraCredentialRotationAction.PendingRemovalCompleted"/>.</item>
    /// <item>Otherwise, if the current credential is within <see cref="EntraCredentialTarget.RotateWithinDays"/>
    /// of expiring (or none has been added yet) — or <paramref name="force"/> is <c>true</c> — and
    /// nothing is already pending removal, adds a new secret and returns
    /// <see cref="EntraCredentialRotationAction.CredentialAdded"/>. The previous credential is
    /// deliberately left in place (not removed) so nothing relying on it breaks mid-transition —
    /// it becomes the next call's pending removal instead.</item>
    /// <item>For <see cref="EntraCredentialType.AppProxyCertificate"/> targets specifically, there is
    /// no grace-period phase at all — Graph holds only a single <c>verifiedCustomDomainKeyCredential</c>
    /// slot, so a due rotation atomically replaces it in one PATCH and returns
    /// <see cref="EntraCredentialRotationAction.CredentialReplaced"/>.</item>
    /// <item>Otherwise, nothing is due — returns <see cref="EntraCredentialOutcome.Skipped"/>.</item>
    /// </list>
    /// Requires the bot's identity to be an Owner of the target object in Entra ID — see
    /// <c>Application.ReadWrite.OwnedBy</c> in docs/setup/entra-id/installation.md.
    /// </summary>
    /// <param name="target">Registration describing which object/credential type to evaluate.</param>
    /// <param name="persistSecretValueAsync">
    /// Invoked exactly once, synchronously, with the raw secret material Graph generates (the
    /// <c>secretText</c> of a new password credential), only when a new credential is added —
    /// <b>before</b> this method returns. Callers use this to write the value straight into Key
    /// Vault without it ever being included in the returned <see cref="EntraCredentialRotationResult"/>
    /// — which, unlike this parameter, flows through Durable Functions orchestration history and
    /// must never carry raw credential material.
    /// </param>
    /// <param name="force">
    /// When <c>true</c>, adds a new credential immediately regardless of how long until the
    /// current one expires (used by the manual "Rotate now" UI action). Still refuses to add a
    /// new credential while one is already pending removal — only one grace-period credential is
    /// tracked per target at a time.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<EntraCredentialRotationResult> EvaluateAndRotateAsync(
        EntraCredentialTarget target,
        Func<string, CancellationToken, Task> persistSecretValueAsync,
        bool force = false,
        CancellationToken cancellationToken = default);
}
