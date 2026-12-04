namespace AutoCert.App.Notifications;

public interface IWebhookPayloadBuilder
{
    object BuildCompleted(string certificateName, DateTimeOffset? expirationDate, IEnumerable<string> dnsNames, string acmeEndpoint);
    object BuildFailed(string certificateName, IEnumerable<string> dnsNames);
    object BuildUpdateAvailable(string currentVersion, string latestVersion);
    object BuildCredentialRotated(string displayName, string objectId, DateTimeOffset? newExpiresAtUtc);
    object BuildCredentialRotationFailed(string displayName, string objectId, string error);
    object BuildTest(string message);
    object BuildAutomationFailed(string certificateName, string targetType, string targetName, string error);
}
