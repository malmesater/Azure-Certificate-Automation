using System.Net;
using System.Net.Mail;

using AutoCert.App.Options;

namespace AutoCert.App.Notifications;

// Plain SMTP AUTH relay (STARTTLS via SmtpUseSsl) — no OAuth, works with any relay that accepts
// username/password client submission (on-prem relay, Microsoft 365 SMTP AUTH, SendGrid/etc. SMTP
// endpoints). See docs/features/notifications/README.md.
internal sealed class SmtpEmailSender(EmailOptions options) : IEmailSender
{
    public async Task SendAsync(string subject, string body, IReadOnlyList<string> recipients, CancellationToken cancellationToken = default)
    {
        if (recipients.Count == 0)
        {
            return;
        }

        using var client = new SmtpClient(options.SmtpHost, options.SmtpPort)
        {
            EnableSsl = options.SmtpUseSsl
        };

        if (!string.IsNullOrEmpty(options.SmtpUsername))
        {
            client.Credentials = new NetworkCredential(options.SmtpUsername, options.SmtpPassword);
        }

        var fromAddress = string.IsNullOrWhiteSpace(options.SmtpFromAddress) ? options.SmtpUsername : options.SmtpFromAddress;

        using var message = new MailMessage
        {
            From = new MailAddress(fromAddress!),
            Subject = subject,
            Body = body
        };

        foreach (var recipient in recipients)
        {
            message.To.Add(recipient);
        }

        await client.SendMailAsync(message, cancellationToken);
    }
}
