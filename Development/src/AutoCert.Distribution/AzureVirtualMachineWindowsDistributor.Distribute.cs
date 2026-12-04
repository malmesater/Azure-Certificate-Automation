
using Azure;
using Azure.Core;
using Azure.ResourceManager.Compute;
using Azure.ResourceManager.Compute.Models;

namespace AutoCert.Distribution;

public sealed partial class AzureVirtualMachineWindowsDistributor
{
    public async Task<DistributionResult> DistributeAsync(DistributionContext context, DistributionTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(target);

        var startedAt = DateTimeOffset.UtcNow;
        var subscriptionId = AzureAppServiceDistributor.ResolveSubscriptionId(target.SubscriptionId, options.Value.SelfResourceId);
        var vmResourceId = new ResourceIdentifier($"/subscriptions/{subscriptionId}/resourceGroups/{target.ResourceGroup}/providers/Microsoft.Compute/virtualMachines/{target.ResourceName}");
        var vm = armClient.GetVirtualMachineResource(vmResourceId);
        // The instance view carries the OS version/name the guest agent last reported, which is
        // what decides whether the Key Vault extension can run its 4.x line on this VM.
        var vmData = (await vm.GetAsync(InstanceViewType.InstanceView, cancellationToken).ConfigureAwait(false)).Value.Data;
        var supportsCurrentExtension = KeyVaultExtensionSettings.SupportsWindowsCurrentExtension(
            vmData.InstanceView?.OSVersion,
            vmData.InstanceView?.OSName,
            vmData.StorageProfile?.ImageReference?.Sku);

        var keyVaultName = context.KeyVaultUri.Host.Split('.')[0];
        var secretUri = KeyVaultExtensionSettings.BuildSecretUri(keyVaultName, target.CertificateName);

        DistributionResult? extensionFailure;
        try
        {
            extensionFailure = await EnsureKeyVaultExtensionAsync(vm, vmData.Location, secretUri, supportsCurrentExtension, secretClient, target, startedAt, cancellationToken).ConfigureAwait(false);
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
            perServiceResults.Add((service, await RunServiceScriptAsync(vm, vmData.Location, context, target, service, keyVaultName, startedAt, cancellationToken).ConfigureAwait(false)));
        }

        var aggregated = ServiceResults.Aggregate(target, startedAt, perServiceResults);

        if (aggregated.Outcome == DistributionOutcome.Succeeded)
        {
            LogDistributed(logger, target.Id);
        }

        return aggregated;
    }

    /// <summary>
    /// Renders, uploads and runs one service's script on the VM, and maps the run command's outcome.
    /// </summary>
    /// <remarks>
    /// <c>iis</c> only rebinds a site to the certificate the Key Vault extension already placed in
    /// the store, so it needs no key material. <c>apache2</c> fetches the certificate from Key Vault
    /// itself — see <see cref="WindowsServices"/> for why the extension's store copy cannot serve
    /// it. Everything from the wrapper script downward is identical either way.
    /// </remarks>
    private async Task<DistributionResult> RunServiceScriptAsync(
        VirtualMachineResource vm,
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
            var siteName = target.Parameters.TryGetValue(WindowsServices.SiteNameParameter, out var configuredSiteName) ? configuredSiteName?.Trim() : null;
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

            var hostName = target.Parameters.TryGetValue(WindowsServices.HostNameParameter, out var configuredHostName) ? configuredHostName?.Trim() ?? "" : "";
            renderedScript = RunCommandScripts.RenderWindowsBindScript(s_bindTemplate, siteName, context.Thumbprint, hostName);
            scriptPath = BuildBindScriptPath(target.CertificateName);
            successMessage = "Certificate binding verified/refreshed on IIS.";
        }

        var wrapperScript = RunCommandScripts.BuildWindowsWrapperScript(ScriptDirectory, scriptPath, renderedScript);

        // A fresh name per attempt+service — Azure requires one, and it doubles as a natural audit
        // trail (each renewal attempt gets its own run-command resource per service) until it's
        // cleaned up below.
        var runCommandName = $"autocert-{DateTimeOffset.UtcNow.Ticks}-{service}";

        var runCommandData = new VirtualMachineRunCommandData(location)
        {
            Source = new VirtualMachineRunCommandScriptSource { Script = wrapperScript },
            TimeoutInSeconds = RunCommandTimeoutSeconds
        };

        var runCommands = vm.GetVirtualMachineRunCommands();
        VirtualMachineRunCommandResource runCommand;
        try
        {
            runCommand = (await runCommands
                .CreateOrUpdateAsync(WaitUntil.Completed, runCommandName, runCommandData, cancellationToken)
                .ConfigureAwait(false)).Value;
        }
        catch (RequestFailedException createEx)
        {
            // Unlike Arc's HybridCompute run-command API (which reports the script's exit code
            // purely via the instance view and leaves the resource's own provisioning state
            // alone), native Azure VMs tie the run-command resource's provisioning state to the
            // script's exit code — so a non-zero exit makes the ARM SDK's WaitUntil.Completed throw
            // here instead of just returning the resource. Fetch it directly instead of trusting
            // the thrown exception, so native Azure VMs get the same structured-result-first
            // mapping Arc already benefits from. Must pass expand: "instanceView" explicitly —
            // without it, Azure's GET response omits the instance view (exit code/output) entirely,
            // regardless of how many times it's retried.
            try
            {
                runCommand = (await runCommands.GetAsync(runCommandName, expand: "instanceView", cancellationToken: cancellationToken).ConfigureAwait(false)).Value;
            }
            catch (RequestFailedException getEx)
            {
                // The resource genuinely isn't there to inspect — either the initial PUT never
                // actually created it (a real ARM-level failure, not just an unfavorable script
                // exit code), or ARM's read-after-write consistency hasn't caught up yet. Surface a
                // clear, actionable failure instead of letting this second, unrelated ARM exception
                // propagate up raw — observed live as a confusing bare "ResourceNotFound" error
                // with no indication a run command was even attempted.
                return DistributionResult.Failure(
                    target,
                    startedAt,
                    $"Run command '{runCommandName}' on Azure VM '{target.ResourceName}' failed to create ({RunCommandScripts.Truncate(createEx.Message, MaxErrorDetailLength)}) and could not be re-fetched afterward ({RunCommandScripts.Truncate(getEx.Message, MaxErrorDetailLength)}).");
            }
        }

        // Azure can consider the run-command resource "done" (provisioning state Succeeded/Failed,
        // which is what both the normal return above and the exception-catch GET above observe)
        // slightly before the instance view's exit code/output are actually written back — on
        // EITHER outcome, not just the exception path. Racing that gap comes back with a
        // still-empty instance view, which RunCommandResultMapper would then misreport as "exited
        // with code (none)" even though the script actually ran to completion and reported its own
        // structured ##ACR-RESULT## outcome. Poll a few more times until it's actually populated.
        runCommand = await WaitForInstanceViewAsync(runCommands, runCommandName, runCommand, cancellationToken).ConfigureAwait(false);

        var result = MapRunCommandResult(target, startedAt, runCommand.Data.InstanceView, context.Thumbprint, successMessage);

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

        return result;
    }
}
