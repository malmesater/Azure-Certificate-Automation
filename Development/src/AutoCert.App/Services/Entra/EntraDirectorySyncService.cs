using AutoCert.Entra;
using AutoCert.Entra.Registry;

using Microsoft.Extensions.Logging;

namespace AutoCert.App.Services.Entra;

/// <summary>
/// Refreshes the persisted, tenant-wide Entra directory snapshot (<see cref="IEntraDirectorySnapshotRegistry"/>)
/// from a live Microsoft Graph listing — invoked every 4 hours by the <c>SyncEntraDirectory</c>
/// timer (00:00, 04:00, ... 20:00 UTC). The App Registrations/Enterprise Applications HTTP endpoints read this
/// snapshot instead of calling Graph on every page load, and it's what lets a newly-created
/// application/service principal show up as "Not managed by AutoCertBot" within a few hours
/// of being created, flipping to "Managed by AutoCertBot" automatically once the bot's own identity is
/// later granted ownership of it.
/// </summary>
public sealed partial class EntraDirectorySyncService(
    IEntraDirectoryService directoryService,
    IEntraDirectorySnapshotRegistry snapshotRegistry,
    ILogger<EntraDirectorySyncService> logger)
{
    public async Task SyncAsync(CancellationToken cancellationToken = default)
    {
        var syncedAtUtc = DateTimeOffset.UtcNow;

        // Each kind is fetched and persisted independently — a Graph failure while listing one
        // kind (e.g. service principals in a sub-tenant, if it doesn't yet have the same Graph
        // permission/consent as its application listing) must not stop the other, already-fetched
        // kind from being persisted, and must not leave that kind silently stuck on a stale
        // snapshot from before the sub-tenant was configured.
        var appRegistrationCount = await SyncKindAsync(
            EntraCredentialKind.AppRegistration,
            async () => (await directoryService.GetAppRegistrationsAsync(cancellationToken).ConfigureAwait(false))
                .Select(a => new EntraDirectorySnapshotEntry(
                    EntraCredentialKind.AppRegistration, a.ObjectId, a.AppId, a.DisplayName, a.IsOwnedByBot, a.IsAppProxy, a.Secrets, a.Certificates, syncedAtUtc,
                    IsSubTenant: a.IsSubTenant, TenantName: a.TenantName, Owners: a.Owners))
                .ToArray(),
            cancellationToken).ConfigureAwait(false);

        var enterpriseApplicationCount = await SyncKindAsync(
            EntraCredentialKind.EnterpriseApplication,
            async () => (await directoryService.GetEnterpriseApplicationsAsync(cancellationToken).ConfigureAwait(false))
                .Select(a => new EntraDirectorySnapshotEntry(
                    EntraCredentialKind.EnterpriseApplication, a.ObjectId, a.AppId, a.DisplayName, a.IsOwnedByBot, a.IsAppProxy, a.Secrets, a.Certificates, syncedAtUtc, a.ApplicationType,
                    IsSubTenant: a.IsSubTenant, TenantName: a.TenantName, Owners: a.Owners))
                .ToArray(),
            cancellationToken).ConfigureAwait(false);

        LogSyncCompleted(logger, appRegistrationCount, enterpriseApplicationCount);
    }

    /// <summary>
    /// Fetches and persists a single <see cref="EntraCredentialKind"/>'s snapshot, catching and
    /// logging any failure so it doesn't propagate and prevent the other kind from syncing. Returns
    /// -1 (rather than 0) on failure, so <see cref="LogSyncCompleted"/> makes a partial failure
    /// visually distinct from "zero objects found".
    /// </summary>
    private async Task<int> SyncKindAsync(
        EntraCredentialKind kind, Func<Task<EntraDirectorySnapshotEntry[]>> fetchEntriesAsync, CancellationToken cancellationToken)
    {
        try
        {
            var entries = await fetchEntriesAsync().ConfigureAwait(false);
            await snapshotRegistry.ReplaceAllAsync(kind, entries, cancellationToken).ConfigureAwait(false);
            return entries.Length;
        }
        catch (Exception ex)
        {
            LogKindSyncFailed(logger, ex, kind);
            return -1;
        }
    }

    [LoggerMessage(LogLevel.Information, "Entra directory sync completed. AppRegistrations: {AppRegistrations}. EnterpriseApplications: {EnterpriseApplications}")]
    private static partial void LogSyncCompleted(ILogger logger, int appRegistrations, int enterpriseApplications);

    [LoggerMessage(LogLevel.Error, "Entra directory sync failed for {Kind} — its snapshot was left unchanged.")]
    private static partial void LogKindSyncFailed(ILogger logger, Exception exception, EntraCredentialKind kind);
}
