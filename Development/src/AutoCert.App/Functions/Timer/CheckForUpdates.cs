using AutoCert.App.Services;

using Microsoft.Azure.Functions.Worker;

namespace AutoCert.App.Functions.Timer;

public class CheckForUpdates(UpdateCheckService updateCheckService)
{
    [Function($"{nameof(CheckForUpdates)}_{nameof(Timer)}")]
    public Task Timer([TimerTrigger("0 0 6 * * *")] TimerInfo timer, CancellationToken cancellationToken)
    {
        return updateCheckService.CheckAsync(cancellationToken);
    }
}
