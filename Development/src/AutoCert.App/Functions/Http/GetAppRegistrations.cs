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
/// Lists every application (App Registration) object in the tenant, from the persisted directory
/// snapshot (refreshed every 4 hours by <c>SyncEntraDirectory</c>) — falling back to a live Microsoft
/// Graph call only when the snapshot hasn't been populated yet (e.g. right after first deploy,
/// before the first sync has run).
/// </summary>
public partial class GetAppRegistrations(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    IEntraDirectoryService directoryService,
    IEntraDirectorySnapshotRegistry snapshotRegistry,
    ILogger<GetAppRegistrations> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(GetAppRegistrations)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "api/entra/app-registrations")] HttpRequest req)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.CanReadEntraDirectory(User))
        {
            return Forbid();
        }

        try
        {
            var snapshot = await snapshotRegistry.GetAsync(EntraCredentialKind.AppRegistration, req.HttpContext.RequestAborted);

            if (snapshot.Count > 0)
            {
                LogAppRegistrationsListed(logger, snapshot.Count);
                return Ok(snapshot.Select(ToSummary).ToArray());
            }

            var appRegistrations = await directoryService.GetAppRegistrationsAsync(req.HttpContext.RequestAborted);

            LogAppRegistrationsListed(logger, appRegistrations.Count);
            return Ok(appRegistrations);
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

    private static EntraAppRegistrationSummary ToSummary(EntraDirectorySnapshotEntry entry) =>
        new(entry.ObjectId, entry.AppId, entry.DisplayName, entry.IsOwnedByBot, entry.IsAppProxy, entry.Secrets, entry.Certificates, entry.IsSubTenant, entry.TenantName, entry.Owners);

    [LoggerMessage(LogLevel.Information, "App registrations listed. Count: {Count}")]
    private static partial void LogAppRegistrationsListed(ILogger logger, int count);

    [LoggerMessage(LogLevel.Error, "Listing app registrations failed with a Microsoft Graph error. Code: {Code}. StatusCode: {StatusCode}")]
    private static partial void LogGraphRequestFailed(ILogger logger, Exception exception, string? code, int? statusCode);
}
