namespace AutoCert.App.Notifications;

public interface IEmailSender
{
    Task SendAsync(string subject, string body, IReadOnlyList<string> recipients, CancellationToken cancellationToken = default);
}
