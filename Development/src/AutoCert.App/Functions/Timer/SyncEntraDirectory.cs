using AutoCert.App.Services.Entra;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Timer;

/// <summary>
/// Sweep every 4 hours (00:00, 04:00, ... 20:00 UTC) that refreshes the persisted, tenant-wide Entra directory snapshot via
/// <see cref="EntraDirectorySyncService.SyncAsync"/> — see that type's remarks for why this
/// exists. A plain timer (not Durable) since a full sync is a single bounded operation, unlike
/// the per-target rotation sweep in <see cref="RotateEntraCredentials"/>.
/// </summary>
public partial class SyncEntraDirectory(
    EntraDirectorySyncService syncService,
    ILogger<SyncEntraDirectory> logger)
{
    [Function($"{nameof(SyncEntraDirectory)}_{nameof(Timer)}")]
    public async Task Timer([TimerTrigger("0 0 */4 * * *")] TimerInfo timer, CancellationToken cancellationToken)
    {
        try
        {
            await syncService.SyncAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogSyncFailed(logger, ex);
        }
    }

    [LoggerMessage(LogLevel.Error, "Entra directory sync failed.")]
    private static partial void LogSyncFailed(ILogger logger, Exception exception);
}
