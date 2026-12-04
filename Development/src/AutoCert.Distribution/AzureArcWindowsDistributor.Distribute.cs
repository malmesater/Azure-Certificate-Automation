using Azure;
using Azure.Core;
using Azure.ResourceManager.HybridCompute;
using Azure.ResourceManager.HybridCompute.Models;

namespace AutoCert.Distribution;

public sealed partial class AzureArcWindowsDistributor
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

        var supportsCurrentExtension = KeyVaultExtensionSettings.SupportsWindowsCurrentExtension(
            machineData.OSVersion,
            machineData.OSSku,
            machineData.OSName);

        var keyVaultName = context.KeyVaultUri.Host.Split('.')[0];
        var secretUri = KeyVaultExtensionSettings.BuildSecretUri(keyVaultName, target.CertificateName);

        DistributionResult? extensionFailure;
        try
        {
            extensionFailure = await EnsureKeyVaultExtensionAsync(machine, machineData.Location, secretUri, supportsCurrentExtension, secretClient, target, startedAt, cancellationToken).ConfigureAwait(false);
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

        var services = WindowsServices.ResolveServices(target);

        if (services.Count == 0)
        {
            // No service configured on this machine — the Key Vault extension delivering the
            // certificate is the entire job. There is no on-machine step left for a runCommand to
            // verify, matching the extension's own pull/self-healing model.
            LogDistributed(logger, target.Id);
            return DistributionResult.Success(
                target,
                startedAt,
                [new DistributionStep("keyvault-extension", DistributionOutcome.Succeeded, "Azure Key Vault VM extension is configured to sync this certificate into the machine's certificate store.")]);
        }

        var perServiceResults = new List<(string Service, DistributionResult Result)>();

        foreach (var service in services)
        {
            perServiceResults.Add((service, await RunServiceScriptAsync(machine, machineData.Location, context, target, service, keyVaultName, startedAt, cancellationToken).ConfigureAwait(false)));
        }

        var aggregated = ServiceResults.Aggregate(target, startedAt, perServiceResults);

        if (aggregated.Outcome == DistributionOutcome.Succeeded)
        {
            LogDistributed(logger, target.Id);
        }

        return aggregated;
    }

    /// <summary>
    /// Renders, uploads and runs one service's script on the Arc machine, and maps the outcome.
    /// </summary>
    /// <remarks>
    /// Identical in shape to <see cref="AzureVirtualMachineWindowsDistributor"/>'s equivalent — only
    /// the ARM run-command types differ (HybridCompute rather than Compute). <c>apache2</c>'s script
    /// detects at runtime that it is on an Arc machine and uses the Hybrid Instance Metadata
    /// Service's challenge-response handshake instead of the Azure VM IMDS endpoint, so the same
    /// rendered template serves both platforms.
    /// </remarks>
    private async Task<DistributionResult> RunServiceScriptAsync(
        HybridComputeMachineResource machine,
        AzureLocation location,
        DistributionContext context,
        DistributionTarget target,
        string service,
        string keyVaultName,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        string renderedScript;
        string scriptPath;
        string successMessage;

        if (string.Equals(service, "apache2", StringComparison.OrdinalIgnoreCase))
        {
            renderedScript = RunCommandScripts.RenderWindowsApacheScript(
                s_apacheTemplate,
                keyVaultName,
                target.CertificateName,
                context.Thumbprint,
                WindowsServices.ResolveApacheServiceName(target),
                WindowsServices.ResolveApacheCertPath(target),
                WindowsServices.ResolveApacheKeyPath(target));
            scriptPath = RunCommandScripts.BuildWindowsScriptPath(ScriptDirectory, target.CertificateName, "apache2");
            successMessage = "Certificate written to disk and Apache restarted.";
        }
        else if (string.Equals(service, "rdgateway", StringComparison.OrdinalIgnoreCase))
        {
            renderedScript = RunCommandScripts.RenderWindowsRdGatewayScript(s_rdGatewayTemplate, context.Thumbprint);
            scriptPath = RunCommandScripts.BuildWindowsScriptPath(ScriptDirectory, target.CertificateName, "rdgateway");
            successMessage = "Remote Desktop Gateway is using the certificate.";
        }
        else if (string.Equals(service, "rdsdeployment", StringComparison.OrdinalIgnoreCase))
        {
            renderedScript = RunCommandScripts.RenderWindowsRdsScript(s_rdsTemplate, keyVaultName, target.CertificateName, context.Thumbprint);
            scriptPath = RunCommandScripts.BuildWindowsScriptPath(ScriptDirectory, target.CertificateName, "rdsdeployment");
            successMessage = "Every role of the Remote Desktop Services deployment is using the certificate.";
        }
        else
        {
            var siteName = target.Parameters.TryGetValue(SiteNameParameter, out var configuredSiteName) ? configuredSiteName?.Trim() : null;
            if (string.IsNullOrEmpty(siteName))
            {
                // Registration validation requires a site name whenever iis is selected, so this is
                // a defensive path for a row written before that check existed: skip IIS rather than
                // failing the whole target (and any other service on it) over a missing parameter.
                return DistributionResult.Success(
                    target,
                    startedAt,
                    [new DistributionStep("iis-skipped", DistributionOutcome.Skipped, "No IIS site name is configured on this target, so there is nothing to rebind.")]);
            }

            var hostName = target.Parameters.TryGetValue(HostNameParameter, out var configuredHostName) ? configuredHostName?.Trim() ?? "" : "";
            renderedScript = RenderScript(s_bindTemplate, siteName, context.Thumbprint, hostName);
            scriptPath = BuildBindScriptPath(target.CertificateName);
            successMessage = "Certificate binding verified/refreshed on IIS.";
        }

        var wrapperScript = RunCommandScripts.BuildWindowsWrapperScript(ScriptDirectory, scriptPath, renderedScript);

        // A fresh name per attempt+service — Azure requires one, and it doubles as a natural audit
        // trail (each renewal attempt gets its own run-command resource per service) until it's
        // cleaned up below.
        var runCommandName = $"autocert-{DateTimeOffset.UtcNow.Ticks}-{service}";

        var runCommandData = new MachineRunCommandData(location)
        {
            Source = new MachineRunCommandScriptSource { Script = wrapperScript },
            TimeoutInSeconds = RunCommandTimeoutSeconds
        };

        var runCommand = (await machine.GetMachineRunCommands()
            .CreateOrUpdateAsync(WaitUntil.Completed, runCommandName, runCommandData, cancellationToken)
            .ConfigureAwait(false)).Value;

        var result = MapRunCommandResult(target, startedAt, runCommand.Data.InstanceView, context.Thumbprint, successMessage);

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

        return result;
    }
}
