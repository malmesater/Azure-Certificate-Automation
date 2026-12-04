using AutoCert.App.Models;
using AutoCert.App.Services;

using Azure.Functions.Worker.Extensions.HttpApi;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

using FromBodyAttribute = Microsoft.Azure.Functions.Worker.Http.FromBodyAttribute;

namespace AutoCert.App.Functions.Http;

public partial class UpdateCertificateSettings(
    IHttpContextAccessor httpContextAccessor,
    AppRoleService appRoleService,
    CertificateOperationService certificateOperationService,
    ILogger<UpdateCertificateSettings> logger) : HttpFunctionBase(httpContextAccessor)
{
    [Function($"{nameof(UpdateCertificateSettings)}_{nameof(HttpStart)}")]
    public async Task<IActionResult> HttpStart(
        [HttpTrigger(AuthorizationLevel.Anonymous, "put", Route = "api/certificates/{certificateName}")] HttpRequest req,
        string certificateName,
        [FromBody] CertificateSettingsUpdateItem update)
    {
        if (!IsAuthenticationEnabled || User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!appRoleService.HasIssueCertificateRole(User))
        {
            return Forbid();
        }

        if (!TryValidateModel(update))
        {
            return ValidationProblem(ModelState);
        }

        var result = await certificateOperationService.UpdateCertificateSettingsAsync(certificateName, update, req.HttpContext.RequestAborted);

        LogSettingsUpdated(logger, certificateName);
        return Ok(result);
    }

    [LoggerMessage(LogLevel.Information, "Certificate settings updated. CertificateName: {CertificateName}")]
    private static partial void LogSettingsUpdated(ILogger logger, string certificateName);
}
