using AutoCert.App.Services;
using AutoCert.Entra;
using AutoCert.Entra.Registry;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Microsoft.Graph.Models.ODataErrors;

namespace AutoCert.App.Functions.Http;

/// <summary>
/// Lists every App Registration and Enterprise Application in the tenant that's published via
/// Microsoft Entra application proxy (see <c>GraphEntraDirectoryService.IsAppProxyApplication</c>
/// for how that's detected). Managed Identities and Microsoft-owned applications are never App
/// Proxy apps, so they're excluded the same way the Enterprise Applications page's own filter
/// excludes them. Read from the persisted directory snapshot (refreshed every 4 hours by
/// <c>SyncEntraDirectory</c>), falling back to a live Microsoft Graph call — independently per
/// kind — only when that kind's snapshot hasn't been populated yet.
/// </summary>
/// <remarks>
/// Each App Registration-kind result's <c>Certificates</c> is replaced with a live per-object
/// Graph <c>beta</c> read of its App Proxy custom-domain certificate (see
/// <see cref="IEntraDirectoryService.GetAppProxyCertificateAsync"/>) — deliberately not the
/// snapshot's generic OAuth-client <c>keyCredentials</c>, which is an unrelated credential
/// concept. Enterprise Application-kind results always get an empty list, since
/// <c>onPremisesPublishing</c> only exists on application objects.
/// </remarks>
public partial class GetAppProxyApplications(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    IEntraDirectoryService directoryService,
    IEntraDirectorySnapshotRegistry snapshotRegistry,
    ILogger<GetAppProxyApplications> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(GetAppProxyApplications)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "api/entra/app-proxy-applications")] HttpRequest req)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.CanReadEntraDirectory(User))
        {
            return Forbid();
        }

        var cancellationToken = req.HttpContext.RequestAborted;

        try
        {
            var appRegistrationResults = await GetAppRegistrationResultsAsync(cancellationToken);
            var enterpriseApplicationResults = await GetEnterpriseApplicationResultsAsync(cancellationToken);

            // Replace the generic OAuth-client keyCredentials-derived Certificates carried over
            // from ToSummary with the App Proxy custom-domain certificate (onPremisesPublishing,
            // Graph beta) — the certificate concept this page actually cares about. Only
            // App Registration-kind entries can have one; onPremisesPublishing lives on the
            // application resource, not servicePrincipal, so Enterprise Application-kind entries
            // always get an empty list.
            var appRegistrationResultsWithAppProxyCertificates = await Task.WhenAll(appRegistrationResults.Select(async summary =>
            {
                var appProxyCertificate = await directoryService.GetAppProxyCertificateAsync(summary.ObjectId, summary.IsSubTenant, cancellationToken);
                return summary with { Certificates = appProxyCertificate is null ? [] : [appProxyCertificate] };
            }));

            var enterpriseApplicationResultsWithoutCertificates = enterpriseApplicationResults.Select(summary => summary with { Certificates = [] });

            var results = appRegistrationResultsWithAppProxyCertificates.Concat(enterpriseApplicationResultsWithoutCertificates).ToArray();

            LogAppProxyApplicationsListed(logger, results.Length);
            return Ok(results);
        }
        catch (ODataError ex)
        {
            LogGraphRequestFailed(logger, ex, ex.Error?.Code, ex.ResponseStatusCode);
            return StatusCode(StatusCodes.Status502BadGateway, new
            {
                error = $"Microsoft Graph request failed ({ex.Error?.Code}): {ex.Error?.Message}. This usually means the " +
                    "Application.ReadWrite.OwnedBy Graph permission hasn't been granted and admin-consented for the bot's " +
                    "identity yet — see docs/setup/entra-id/installation.md's Entra ID credential rotation section."
            });
        }
    }

    private async Task<IEnumerable<EntraAppProxyApplicationSummary>> GetAppRegistrationResultsAsync(CancellationToken cancellationToken)
    {
        var snapshot = await snapshotRegistry.GetAsync(EntraCredentialKind.AppRegistration, cancellationToken);

        if (snapshot.Count > 0)
        {
            return snapshot.Where(entry => entry.IsAppProxy).Select(ToSummary);
        }

        var appRegistrations = await directoryService.GetAppRegistrationsAsync(cancellationToken);
        return appRegistrations.Where(a => a.IsAppProxy).Select(ToSummary);
    }

    private async Task<IEnumerable<EntraAppProxyApplicationSummary>> GetEnterpriseApplicationResultsAsync(CancellationToken cancellationToken)
    {
        var snapshot = await snapshotRegistry.GetAsync(EntraCredentialKind.EnterpriseApplication, cancellationToken);

        if (snapshot.Count > 0)
        {
            return snapshot.Where(IsIncludedEnterpriseApplication).Select(ToSummary);
        }

        var enterpriseApplications = await directoryService.GetEnterpriseApplicationsAsync(cancellationToken);
        return enterpriseApplications.Where(IsIncludedEnterpriseApplication).Select(ToSummary);
    }

    private static bool IsIncludedEnterpriseApplication(EntraDirectorySnapshotEntry entry) =>
        entry.IsAppProxy && (entry.ApplicationType ?? EntraApplicationType.EnterpriseApplication) == EntraApplicationType.EnterpriseApplication;

    private static bool IsIncludedEnterpriseApplication(EntraEnterpriseApplicationSummary summary) =>
        summary.IsAppProxy && summary.ApplicationType == EntraApplicationType.EnterpriseApplication;

    private static EntraAppProxyApplicationSummary ToSummary(EntraDirectorySnapshotEntry entry) =>
        new(entry.Kind, entry.ObjectId, entry.AppId, entry.DisplayName, entry.IsOwnedByBot, entry.Secrets, entry.Certificates, entry.IsSubTenant, entry.TenantName, entry.Owners);

    private static EntraAppProxyApplicationSummary ToSummary(EntraAppRegistrationSummary summary) =>
        new(EntraCredentialKind.AppRegistration, summary.ObjectId, summary.AppId, summary.DisplayName, summary.IsOwnedByBot, summary.Secrets, summary.Certificates, summary.IsSubTenant, summary.TenantName, summary.Owners);

    private static EntraAppProxyApplicationSummary ToSummary(EntraEnterpriseApplicationSummary summary) =>
        new(EntraCredentialKind.EnterpriseApplication, summary.ObjectId, summary.AppId, summary.DisplayName, summary.IsOwnedByBot, summary.Secrets, summary.Certificates, summary.IsSubTenant, summary.TenantName, summary.Owners);

    [LoggerMessage(LogLevel.Information, "App proxy applications listed. Count: {Count}")]
    private static partial void LogAppProxyApplicationsListed(ILogger logger, int count);

    [LoggerMessage(LogLevel.Error, "Listing app proxy applications failed with a Microsoft Graph error. Code: {Code}. StatusCode: {StatusCode}")]
    private static partial void LogGraphRequestFailed(ILogger logger, Exception exception, string? code, int? statusCode);
}
