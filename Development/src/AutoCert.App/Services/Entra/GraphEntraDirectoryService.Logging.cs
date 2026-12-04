using Microsoft.Extensions.Logging;

namespace AutoCert.App.Services.Entra;

public sealed partial class GraphEntraDirectoryService
{
    [LoggerMessage(LogLevel.Warning, "Failed to resolve an Entra app's own object id from its Graph access token. Ownership checks will report false for every object in that tenant.")]
    private static partial void LogBotObjectIdResolutionFailed(ILogger logger, Exception exception);

    [LoggerMessage(LogLevel.Error, "Entra credential rotation failed. ObjectId: {ObjectId}. TargetId: {TargetId}")]
    private static partial void LogRotationFailed(ILogger logger, Exception exception, string objectId, string targetId);

    [LoggerMessage(LogLevel.Warning, "Failed to read the App Proxy custom-domain certificate for object {ObjectId}.")]
    private static partial void LogAppProxyCertificateReadFailed(ILogger logger, Exception exception, string objectId);

    [LoggerMessage(LogLevel.Warning, "Failed to resolve display name/mail for a batch of {Count} owner id(s) via directoryObjects/getByIds — " +
        "affected owners will show only their id. This usually means the reading identity (bot or reader app) is missing the User.Read.All " +
        "Microsoft Graph permission — see docs/setup/entra-id/installation.md.")]
    private static partial void LogOwnerResolutionFailed(ILogger logger, Exception exception, int count);

    [LoggerMessage(LogLevel.Debug, "App Proxy custom-domain certificate PATCH request body for object {ObjectId}: {RequestBodyJson}")]
    private static partial void LogAppProxyPatchRequestBody(ILogger logger, string objectId, string requestBodyJson);
}
