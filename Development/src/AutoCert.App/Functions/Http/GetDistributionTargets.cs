using AutoCert.App.Services;
using AutoCert.Distribution.Registry;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace AutoCert.App.Functions.Http;

public partial class GetDistributionTargets(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    DistributionRegistrationService registrationService,
    ILogger<GetDistributionTargets> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(GetDistributionTargets)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "api/distribution/targets")] HttpRequest req)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.CanReadDistributionTargets(User))
        {
            return Forbid();
        }

        var certificateName = req.Query["certificateName"].ToString();
        var vaultName = req.Query["vaultName"].ToString();
        var targets = await registrationService.ListAsync(
            certificateName: string.IsNullOrWhiteSpace(certificateName) ? null : certificateName,
            vaultName: string.IsNullOrWhiteSpace(vaultName) ? null : vaultName,
            cancellationToken: req.HttpContext.RequestAborted);

        // Phase 40 Part 2: role check above decides whether the caller can read distribution
        // targets at all; this narrows the list to the ones their scope actually covers.
        var visibleTargets = targets.Where(target => appRoleService.CanAccessScope(User, target.Scope)).ToArray();

        LogTargetsListed(logger, visibleTargets.Length, certificateName ?? "(all)");
        return Ok(visibleTargets);
    }

    [LoggerMessage(LogLevel.Information, "Distribution targets listed. Count: {Count}. CertificateName: {CertificateName}")]
    private static partial void LogTargetsListed(ILogger logger, int count, string certificateName);
}
