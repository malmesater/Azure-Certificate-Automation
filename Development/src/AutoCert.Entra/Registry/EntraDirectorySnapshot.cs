namespace AutoCert.Entra.Registry;

/// <summary>
/// One row of the persisted, tenant-wide Entra directory snapshot — the result of the
/// <c>SyncEntraDirectory</c> timer sweep (every 4 hours). Mirrors <see cref="EntraAppRegistrationSummary"/>/
/// <see cref="EntraEnterpriseApplicationSummary"/> (see <see cref="IEntraDirectoryService"/>) plus
/// <see cref="Kind"/> and <see cref="SyncedAtUtc"/>, so both the App Registrations and Enterprise
/// Applications pages can be served straight from storage instead of a live Graph call on every
/// page load — see docs/features/entra-credential-rotation/README.md.
/// </summary>
public sealed record EntraDirectorySnapshotEntry(
    EntraCredentialKind Kind,
    string ObjectId,
    string AppId,
    string DisplayName,
    bool IsOwnedByBot,
    bool IsAppProxy,
    IReadOnlyList<EntraCredentialSummary> Secrets,
    IReadOnlyList<EntraCredentialSummary> Certificates,
    DateTimeOffset SyncedAtUtc,
    EntraApplicationType? ApplicationType = null,
    bool IsSubTenant = false,
    string TenantName = "This tenant",
    IReadOnlyList<EntraOwnerSummary>? Owners = null)
{
    /// <summary>The object's owners in Entra ID, as configured there — see <see cref="EntraOwnerSummary"/>.</summary>
    public IReadOnlyList<EntraOwnerSummary> Owners { get; init; } = Owners ?? [];
}

/// <summary>
/// Storage-agnostic contract for the persisted, tenant-wide Entra directory snapshot. Written
/// every 4 hours by the <c>SyncEntraDirectory</c> timer (via <c>EntraDirectorySyncService</c>);
/// read by the App Registrations/Enterprise Applications HTTP endpoints.
/// </summary>
public interface IEntraDirectorySnapshotRegistry
{
    /// <summary>Gets every persisted entry of the given <paramref name="kind"/>.</summary>
    Task<IReadOnlyList<EntraDirectorySnapshotEntry>> GetAsync(EntraCredentialKind kind, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically replaces every persisted entry of the given <paramref name="kind"/> with
    /// <paramref name="entries"/> — objects no longer present in <paramref name="entries"/> (e.g.
    /// deleted from the tenant since the last sync) are removed.
    /// </summary>
    Task ReplaceAllAsync(EntraCredentialKind kind, IReadOnlyList<EntraDirectorySnapshotEntry> entries, CancellationToken cancellationToken = default);
}
