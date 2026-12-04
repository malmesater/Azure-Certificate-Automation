using AutoCert.App.Infrastructure;
using AutoCert.App.Options;

namespace AutoCert.App.Notifications;

internal class GenericPayloadBuilder(AutoCertOptions options) : IWebhookPayloadBuilder
{
    public object BuildCompleted(string certificateName, DateTimeOffset? expirationDate, IEnumerable<string> dnsNames, string acmeEndpoint)
    {
        return new
        {
            certificateName,
            expirationDate,
            dnsNames,
            acmeEndpoint,
            keyVaultName = new Uri(options.VaultBaseUrl).Host,
            functionAppName = Constants.FunctionAppName
        };
    }

    public object BuildFailed(string certificateName, IEnumerable<string> dnsNames)
    {
        return new
        {
            certificateName,
            dnsNames,
            keyVaultName = new Uri(options.VaultBaseUrl).Host,
            functionAppName = Constants.FunctionAppName
        };
    }

    public object BuildUpdateAvailable(string currentVersion, string latestVersion)
    {
        return new
        {
            currentVersion,
            latestVersion,
            functionAppName = Constants.FunctionAppName
        };
    }

    public object BuildCredentialRotated(string displayName, string objectId, DateTimeOffset? newExpiresAtUtc)
    {
        return new
        {
            displayName,
            objectId,
            newExpiresAtUtc,
            functionAppName = Constants.FunctionAppName
        };
    }

    public object BuildCredentialRotationFailed(string displayName, string objectId, string error)
    {
        return new
        {
            displayName,
            objectId,
            error,
            functionAppName = Constants.FunctionAppName
        };
    }

    public object BuildTest(string message)
    {
        return new
        {
            message,
            functionAppName = Constants.FunctionAppName
        };
    }

    public object BuildAutomationFailed(string certificateName, string targetType, string targetName, string error)
    {
        return new
        {
            certificateName,
            targetType,
            targetName,
            error,
            functionAppName = Constants.FunctionAppName
        };
    }
}
