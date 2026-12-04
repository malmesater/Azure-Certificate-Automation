using AutoCert.App.Options;

using Microsoft.Graph;

namespace AutoCert.App.Notifications;

internal static class EmailSenderFactory
{
    public static IEmailSender Create(EmailOptions options, GraphServiceClient graphClient)
    {
        return options.Provider switch
        {
            EmailProvider.Graph => new GraphEmailSender(graphClient, options),
            EmailProvider.Smtp => new SmtpEmailSender(options),
            _ => new NullEmailSender()
        };
    }

    // Provider is None (or not yet configured): EmailInvoker already gates on Provider before
    // calling the sender, so this is never actually invoked — it just keeps DI non-null.
    private sealed class NullEmailSender : IEmailSender
    {
        public Task SendAsync(string subject, string body, IReadOnlyList<string> recipients, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
