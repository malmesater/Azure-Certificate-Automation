using Azure;
using Azure.Core;
using Azure.ResourceManager.HybridCompute;
using Azure.ResourceManager.HybridCompute.Models;

namespace AutoCert.Distribution;

public sealed partial class AzureArcLinuxDistributor
{
    public async Task<DistributionResult> DistributeAsync(DistributionContext context, DistributionTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(target);

        var startedAt = DateTimeOffset.UtcNow;
        var subscriptionId = AzureAppServiceDistributor.ResolveSubscriptionId(target.SubscriptionId, options.Value.SelfResourceId);
        var machineResourceId = new ResourceIdentifier($"/subscriptions/{subscriptionId}/resourceGroups/{target.ResourceGroup}/providers/Microsoft.HybridCompute/machines/{target.ResourceName}");
        var machine = armClient.GetHybridComputeMachineResource(machineResourceId);
        var machineData = (await machine.GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Value.Data;

        var keyVaultName = context.KeyVaultUri.Host.Split('.')[0];
        var secretUri = KeyVaultExtensionSettings.BuildSecretUri(keyVaultName, target.CertificateName);
        var serviceUser = target.Parameters.TryGetValue(ServiceUserParameter, out var configuredServiceUser) ? configuredServiceUser?.Trim() : null;

        DistributionResult? extensionFailure;
        try
        {
            extensionFailure = await EnsureKeyVaultExtensionAsync(machine, machineData.Location, secretUri, serviceUser, secretClient, target, startedAt, cancellationToken).ConfigureAwait(false);
        }
        catch (RequestFailedException ex)
        {
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Failed to install/update the Azure Key Vault VM extension on Arc machine '{target.ResourceName}': {RunCommandScripts.Truncate(ex.Message, MaxErrorDetailLength)}");
        }

        if (extensionFailure is not null)
        {
            return extensionFailure;
        }

        var services = LinuxServices.ResolveServices(target);
        if (services.Count == 0)
        {
            // No web server configured on this machine — the Key Vault extension delivering the
            // certificate is the entire job, same as AzureArcWindowsDistributor's no-siteName case.
            // There is no on-machine step left for a runCommand to verify.
            LogDistributed(logger, target.Id);
            return DistributionResult.Success(
                target,
                startedAt,
                [new DistributionStep("keyvault-extension", DistributionOutcome.Succeeded, "Azure Key Vault VM extension is configured to sync this certificate into the machine's certificate store.")]);
        }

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

            var runCommandData = new MachineRunCommandData(machineData.Location)
            {
                Source = new MachineRunCommandScriptSource { Script = wrapperScript },
                TimeoutInSeconds = RunCommandTimeoutSeconds
            };

            var runCommand = (await machine.GetMachineRunCommands()
                .CreateOrUpdateAsync(WaitUntil.Completed, runCommandName, runCommandData, cancellationToken)
                .ConfigureAwait(false)).Value;

            perServiceResults.Add((service, MapRunCommandResult(target, startedAt, runCommand.Data.InstanceView, context.Thumbprint)));

            // Best-effort cleanup so the machine's resource list doesn't accumulate one run-command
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
}
