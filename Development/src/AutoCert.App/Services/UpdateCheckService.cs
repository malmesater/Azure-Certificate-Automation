using System.Net.Http.Headers;
using System.Text.Json;

using AutoCert.App.Infrastructure;
using AutoCert.App.Models;
using AutoCert.App.Notifications;
using AutoCert.App.Options;

using Azure;
using Azure.Core;
using Azure.Storage.Blobs;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCert.App.Services;

/// <summary>The newest published release: its version, and its release page when the source has one.</summary>
public sealed record LatestRelease(string Version, string? ReleaseUrl);

// Finds the newest published version — the tag of a public repository's latest GitHub Release, or
// the "version" metadata Release.ps1 stamps on the latest release blob — and compares it against the
// running app's own version. Two consumers:
//   - the daily timer (CheckAsync), which notifies every channel ONCE per new version, remembering
//     the last version it announced in the app's own state container, so a deployment that stays
//     behind for weeks is not reminded every morning;
//   - the web UI (GetVersionInfoAsync), which shows the update in the footer.
// Best-effort throughout: release checking isn't configured on every environment, and a check
// failing (missing RBAC, network blip, API rate limit) is never more than a skipped check.
public partial class UpdateCheckService(
    IOptions<AutoCertOptions> options,
    TokenCredential credential,
    IHttpClientFactory httpClientFactory,
    BlobContainerClient stateContainer,
    WebhookInvoker webhookInvoker,
    ServiceDeskInvoker serviceDeskInvoker,
    EmailInvoker emailInvoker,
    ILogger<UpdateCheckService> logger)
{
    private const string LatestBlobName = "autocert-latest.zip";
    private const string VersionMetadataKey = "version";
    private const string NotifiedStateBlobName = "update-check/last-notified-version.txt";

    // The web UI asks on every page load; the release source is asked at most this often per
    // instance. GitHub's anonymous API allows 60 requests an hour per outbound IP.
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromHours(1);

    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private LatestRelease? _cachedRelease;
    private DateTimeOffset _cachedAtUtc = DateTimeOffset.MinValue;

    public async Task CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var latest = await GetLatestReleaseAsync(forceRefresh: true, cancellationToken);

            if (latest is null)
            {
                return;
            }

            var currentVersion = Constants.ApplicationVersion;

            if (!IsNewer(latest.Version, currentVersion))
            {
                return;
            }

            LogUpdateAvailable(logger, options.Value.Release?.Channel ?? "stable", currentVersion, latest.Version);

            if (string.Equals(await ReadLastNotifiedVersionAsync(cancellationToken), latest.Version, StringComparison.OrdinalIgnoreCase))
            {
                LogAlreadyNotified(logger, latest.Version);
                return;
            }

            await Task.WhenAll(
                webhookInvoker.SendUpdateAvailableEventAsync(currentVersion, latest.Version),
                serviceDeskInvoker.SendUpdateAvailableEventAsync(currentVersion, latest.Version),
                emailInvoker.SendUpdateAvailableEventAsync(currentVersion, latest.Version));

            await WriteLastNotifiedVersionAsync(latest.Version, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogUpdateCheckFailed(logger, ex);
        }
    }

    public async Task<VersionInfo> GetVersionInfoAsync(CancellationToken cancellationToken = default)
    {
        var currentVersion = Constants.ApplicationVersion;
        LatestRelease? latest = null;

        try
        {
            latest = await GetLatestReleaseAsync(forceRefresh: false, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogUpdateCheckFailed(logger, ex);
        }

        return new VersionInfo
        {
            Current = ParseVersion(currentVersion)?.ToString() ?? currentVersion,
            Latest = latest?.Version.TrimStart('v', 'V'),
            UpdateAvailable = latest is not null && IsNewer(latest.Version, currentVersion),
            ReleaseUrl = latest?.ReleaseUrl
        };
    }

    /// <summary>The newest published release, or null when no release source is configured or it carries no version.</summary>
    private async Task<LatestRelease?> GetLatestReleaseAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        if (!forceRefresh && DateTimeOffset.UtcNow - _cachedAtUtc < CacheLifetime)
        {
            return _cachedRelease;
        }

        await _refreshGate.WaitAsync(cancellationToken);

        try
        {
            if (!forceRefresh && DateTimeOffset.UtcNow - _cachedAtUtc < CacheLifetime)
            {
                return _cachedRelease;
            }

            var release = options.Value.Release;
            LatestRelease? latest = null;

            if (!string.IsNullOrWhiteSpace(release?.GitHubRepository))
            {
                latest = await ReadGitHubLatestReleaseAsync(httpClientFactory.CreateClient(), release.GitHubRepository, cancellationToken);
            }
            else if (!string.IsNullOrWhiteSpace(release?.StorageAccountName) && !string.IsNullOrWhiteSpace(release.ContainerName))
            {
                latest = await ReadStorageLatestReleaseAsync(release.StorageAccountName, release.ContainerName, cancellationToken);
            }

            if (release is not null && latest is null)
            {
                LogVersionMetadataMissing(logger);
            }

            _cachedRelease = latest;
            _cachedAtUtc = DateTimeOffset.UtcNow;

            return latest;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task<LatestRelease?> ReadStorageLatestReleaseAsync(string storageAccountName, string containerName, CancellationToken cancellationToken)
    {
        var blobUri = new Uri($"https://{storageAccountName}.blob.core.windows.net/{containerName}/{LatestBlobName}");
        var blobClient = new BlobClient(blobUri, credential);

        var properties = (await blobClient.GetPropertiesAsync(cancellationToken: cancellationToken)).Value;

        return properties.Metadata.TryGetValue(VersionMetadataKey, out var version) && !string.IsNullOrWhiteSpace(version)
            ? new LatestRelease(version, null)
            : null;
    }

    /// <summary>
    /// <paramref name="repository"/>'s latest GitHub Release. "Latest" is GitHub's own notion: the
    /// newest release that is neither a draft nor a pre-release. Unauthenticated — the repository is
    /// public, and the calls made are far inside the anonymous rate limit.
    /// </summary>
    internal static async Task<LatestRelease?> ReadGitHubLatestReleaseAsync(HttpClient httpClient, string repository, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repository.Trim('/')}/releases/latest");

        // GitHub's API rejects requests without a User-Agent.
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("AutoCert", ParseVersion(Constants.ApplicationVersion)?.ToString() ?? "unknown"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using var response = await httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = document.RootElement;

        if (!root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(tag.GetString()))
        {
            return null;
        }

        var releaseUrl = root.TryGetProperty("html_url", out var url) && url.ValueKind == JsonValueKind.String ? url.GetString() : null;

        return new LatestRelease(tag.GetString()!, releaseUrl);
    }

    // A failure to read or write the "already notified" marker never stops the check: at worst the
    // same version is announced twice, which beats not announcing it at all.
    private async Task<string?> ReadLastNotifiedVersionAsync(CancellationToken cancellationToken)
    {
        try
        {
            var content = await stateContainer.GetBlobClient(NotifiedStateBlobName).DownloadContentAsync(cancellationToken);

            return content.Value.Content.ToString().Trim();
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
        catch (RequestFailedException ex)
        {
            LogNotifiedStateUnavailable(logger, ex);
            return null;
        }
    }

    private async Task WriteLastNotifiedVersionAsync(string version, CancellationToken cancellationToken)
    {
        try
        {
            await stateContainer.CreateIfNotExistsAsync(cancellationToken: cancellationToken);
            await stateContainer.GetBlobClient(NotifiedStateBlobName).UploadAsync(BinaryData.FromString(version), overwrite: true, cancellationToken);
        }
        catch (RequestFailedException ex)
        {
            LogNotifiedStateUnavailable(logger, ex);
        }
    }

    internal static bool IsNewer(string latestVersion, string currentVersion)
    {
        var latest = ParseVersion(latestVersion);

        if (latest is null)
        {
            return false;
        }

        var current = ParseVersion(currentVersion);

        return current is null || latest > current;
    }

    // Release.ps1 versions look like "1.0.0" (optionally "v1.0.0"); Constants.ApplicationVersion
    // looks like "1.0.0+<git-sha>". System.Version natively handles our 3-4 segment MAJOR.MINOR.PATCH[.REVISION] scheme.
    internal static Version? ParseVersion(string value)
    {
        var normalized = value.Trim().TrimStart('v', 'V').Split('+')[0];

        return Version.TryParse(normalized, out var version) ? version : null;
    }

    [LoggerMessage(LogLevel.Information, "A newer AutoCert {Channel} release is available. CurrentVersion: {CurrentVersion}. LatestVersion: {LatestVersion}")]
    private static partial void LogUpdateAvailable(ILogger logger, string channel, string currentVersion, string latestVersion);

    [LoggerMessage(LogLevel.Information, "Update notification for {LatestVersion} was already sent; not sending it again.")]
    private static partial void LogAlreadyNotified(ILogger logger, string latestVersion);

    [LoggerMessage(LogLevel.Debug, "The latest release carries no version; skipping update check.")]
    private static partial void LogVersionMetadataMissing(ILogger logger);

    [LoggerMessage(LogLevel.Warning, "Update check failed and was skipped.")]
    private static partial void LogUpdateCheckFailed(ILogger logger, Exception exception);

    [LoggerMessage(LogLevel.Warning, "Could not read or record which update was last announced; the announcement may repeat.")]
    private static partial void LogNotifiedStateUnavailable(ILogger logger, Exception exception);
}
