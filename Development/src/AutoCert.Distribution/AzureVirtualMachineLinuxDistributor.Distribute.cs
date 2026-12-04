using Azure;
using Azure.Core;
using Azure.ResourceManager.Compute;
using Azure.ResourceManager.Compute.Models;

namespace AutoCert.Distribution;

public sealed partial class AzureVirtualMachineLinuxDistributor
{
    public async Task<DistributionResult> DistributeAsync(DistributionContext context, DistributionTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(target);

        var startedAt = DateTimeOffset.UtcNow;
        var subscriptionId = AzureAppServiceDistributor.ResolveSubscriptionId(target.SubscriptionId, options.Value.SelfResourceId);
        var vmResourceId = new ResourceIdentifier($"/subscriptions/{subscriptionId}/resourceGroups/{target.ResourceGroup}/providers/Microsoft.Compute/virtualMachines/{target.ResourceName}");
        var vm = armClient.GetVirtualMachineResource(vmResourceId);
        var vmData = (await vm.GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Value.Data;

        var keyVaultName = context.KeyVaultUri.Host.Split('.')[0];
        var secretUri = KeyVaultExtensionSettings.BuildSecretUri(keyVaultName, target.CertificateName);
        var serviceUser = target.Parameters.TryGetValue(ServiceUserParameter, out var configuredServiceUser) ? configuredServiceUser?.Trim() : null;

        DistributionResult? extensionFailure;
        try
        {
            extensionFailure = await EnsureKeyVaultExtensionAsync(vm, vmData.Location, secretUri, serviceUser, secretClient, target, startedAt, cancellationToken).ConfigureAwait(false);
        }
        catch (RequestFailedException ex)
        {
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Failed to install/update the Azure Key Vault VM extension on Azure VM '{target.ResourceName}': {RunCommandScripts.Truncate(ex.Message, MaxErrorDetailLength)}");
        }

        if (extensionFailure is not null)
        {
            return extensionFailure;
        }

        var services = LinuxServices.ResolveServices(target);
        if (services.Count == 0)
        {
            // No web server configured on this machine — the Key Vault extension delivering the
            // certificate is the entire job. There is no on-machine step left for a runCommand to
            // verify.
            LogDistributed(logger, target.Id);
            return DistributionResult.Success(
                target,
                startedAt,
                [new DistributionStep("keyvault-extension", DistributionOutcome.Succeeded, "Azure Key Vault VM extension is configured to sync this certificate into the machine's certificate store.")]);
        }

        var runCommands = vm.GetVirtualMachineRunCommands();
        var perServiceResults = new List<(string Service, DistributionResult Result)>();

        foreach (var service in services)
        {
            var template = GetTemplate(service);
            var renderedScript = RenderScript(template, keyVaultName, target.CertificateName, context.Thumbprint);
            var scriptPath = BuildScriptPath(target.CertificateName, service);
            var wrapperScript = RunCommandScripts.BuildLinuxWrapperScript(ScriptDirectory, scriptPath, renderedScript);

            // A fresh name per attempt+service — Azure requires one, and it doubles as a natural
            // audit trail (each renewal attempt gets its own run-command resource per service)
            // until it's cleaned up below.
            var runCommandName = $"autocert-{DateTimeOffset.UtcNow.Ticks}-{service}";

            var runCommandData = new VirtualMachineRunCommandData(vmData.Location)
            {
                Source = new VirtualMachineRunCommandScriptSource { Script = wrapperScript },
                TimeoutInSeconds = RunCommandTimeoutSeconds
            };

            VirtualMachineRunCommandResource runCommand;
            try
            {
                runCommand = (await runCommands
                    .CreateOrUpdateAsync(WaitUntil.Completed, runCommandName, runCommandData, cancellationToken)
                    .ConfigureAwait(false)).Value;
            }
            catch (RequestFailedException)
            {
                // Unlike Arc's HybridCompute run-command API (which reports the script's exit code
                // purely via the instance view and leaves the resource's own provisioning state
                // alone), native Azure VMs tie the run-command resource's provisioning state to the
                // script's exit code — so a non-zero exit (even from a script that otherwise emitted
                // an equivalent success indicator) makes the ARM SDK's WaitUntil.Completed throw here
                // instead of just returning the resource. Fetch it directly instead of trusting the
                // thrown exception, so native Azure VMs get the same structured-result-first mapping
                // Arc already benefits from. Must pass expand: "instanceView" explicitly — without it,
                // Azure's GET response omits the instance view (exit code/output) entirely, regardless
                // of how many times it's retried.
                runCommand = (await runCommands.GetAsync(runCommandName, expand: "instanceView", cancellationToken: cancellationToken).ConfigureAwait(false)).Value;
            }

            // Azure can consider the run-command resource "done" (provisioning state Succeeded/Failed,
            // which is what both the normal return above and the exception-catch GET above observe)
            // slightly before the instance view's exit code/output are actually written back — on
            // EITHER outcome, not just the exception path. Racing that gap comes back with a
            // still-empty instance view, which RunCommandResultMapper would then misreport as "exited
            // with code (none)" even though the script actually ran to completion and reported its own
            // result. Poll a few more times until it's actually populated.
            runCommand = await WaitForInstanceViewAsync(runCommands, runCommandName, runCommand, cancellationToken).ConfigureAwait(false);

            perServiceResults.Add((service, MapRunCommandResult(target, startedAt, runCommand.Data.InstanceView, context.Thumbprint)));

            // Best-effort cleanup so the VM's resource list doesn't accumulate one run-command
            // resource per renewal — a failed delete doesn't affect the distribution outcome above,
            // it just leaves one extra resource behind for the next attempt to ignore.
            try
            {
                await runCommand.DeleteAsync(WaitUntil.Started, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogRunCommandCleanupFailed(logger, ex, target.Id, runCommandName);
            }
        }

        var result = LinuxServices.AggregateServiceResults(target, startedAt, perServiceResults);

        if (result.Outcome == DistributionOutcome.Succeeded)
        {
            LogDistributed(logger, target.Id);
        }

        return result;
    }

    /// <summary>
    /// Polls the run-command resource a few more times if its instance view isn't populated yet —
    /// see <see cref="DistributeAsync"/>'s remarks on why the very first observation can race the
    /// instance view being written back.
    /// </summary>
    private static async Task<VirtualMachineRunCommandResource> WaitForInstanceViewAsync(
        VirtualMachineRunCommandCollection runCommands,
        string runCommandName,
        VirtualMachineRunCommandResource runCommand,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0;
             attempt < 4 && runCommand.Data.InstanceView?.ExitCode is null && string.IsNullOrEmpty(runCommand.Data.InstanceView?.Output);
             attempt++)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
            runCommand = (await runCommands.GetAsync(runCommandName, expand: "instanceView", cancellationToken: cancellationToken).ConfigureAwait(false)).Value;
        }

        return runCommand;
    }
}
