using AutoCert.App.Options;

using Microsoft.Graph;
using Microsoft.Graph.Models;
using Microsoft.Graph.Users.Item.SendMail;

namespace AutoCert.App.Notifications;

// Sends via POST /users/{upn}/sendMail, authenticated as the bot's own identity (the same
// GraphServiceClient used for Entra credential rotation) — requires the Mail.Send Graph
// *application* permission (admin-consented, tenant-wide) plus, typically, an Exchange Online
// application access policy scoping which mailbox(es) the app is allowed to send as. See
// docs/features/notifications/README.md.
internal sealed class GraphEmailSender(GraphServiceClient graphClient, EmailOptions options) : IEmailSender
{
    public async Task SendAsync(string subject, string body, IReadOnlyList<string> recipients, CancellationToken cancellationToken = default)
    {
        if (recipients.Count == 0)
        {
            return;
        }

        var message = new Message
        {
            Subject = subject,
            Body = new ItemBody { ContentType = BodyType.Text, Content = body },
            ToRecipients = recipients.Select(address => new Recipient { EmailAddress = new EmailAddress { Address = address } }).ToList()
        };

        await graphClient.Users[options.GraphSenderUserPrincipalName].SendMail.PostAsync(new SendMailPostRequestBody
        {
            Message = message,
            SaveToSentItems = false
        }, cancellationToken: cancellationToken);
    }
}
