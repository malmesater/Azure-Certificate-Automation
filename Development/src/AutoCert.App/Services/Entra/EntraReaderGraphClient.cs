using Microsoft.Graph;

namespace AutoCert.App.Services.Entra;

/// <summary>
/// Optional secondary <see cref="GraphServiceClient"/>, authenticated as a separate, read-only
/// "reader app" (see <see cref="AutoCert.Entra.EntraReaderAppOptions"/> and
/// docs/setup/entra-id/installation.md), used for tenant-wide Graph listing calls. <see cref="Client"/> is
/// <see langword="null"/> when no reader app is configured (or its Key Vault secret hasn't been
/// provisioned yet), in which case <see cref="GraphEntraDirectoryService"/> falls back to the
/// bot's own managed-identity client for every Graph call, exactly as before this feature existed.
/// </summary>
public sealed class EntraReaderGraphClient(GraphServiceClient? client)
{
    public GraphServiceClient? Client { get; } = client;
}
