using System.Text.Json.Nodes;

using Azure;
using Azure.Core;
using Azure.ResourceManager.Compute;
using Azure.Security.KeyVault.Secrets;

namespace AutoCert.Distribution;

public sealed partial class AzureVirtualMachineWindowsDistributor
{
    /// <summary>
    /// Ensures the Azure Key Vault VM extension exists on this VM and observes
    /// <paramref name="secretUri"/>, merging it into whatever certificates the extension already
    /// observes (never replacing them — a VM can host several certificates) and always bumping
    /// <c>forceUpdateTag</c> so a rotation on an already-observed certificate still gets a prompt
    /// re-sync check rather than waiting for the next scheduled poll. Before merging, prunes any
    /// already-observed certificate that no longer exists in the bot's own Key Vault — see
    /// <see cref="KeyVaultExtensionSettings.PruneUnreachableObservedCertificatesAsync"/> — since a
    /// single stale entry left behind by a deleted/renamed/revoked certificate otherwise blocks
    /// delivery of every certificate on the machine, not just the stale one. Returns a failure
    /// <see cref="DistributionResult"/> if the extension doesn't reach a Succeeded provisioning
    /// state, or <c>null</c> on success.
    /// </summary>
    private static async Task<DistributionResult?> EnsureKeyVaultExtensionAsync(
        VirtualMachineResource vm,
        AzureLocation location,
        string secretUri,
        bool? supportsCurrentExtension,
        SecretClient secretClient,
        DistributionTarget target,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        var extensions = vm.GetVirtualMachineExtensions();

        var existing = await extensions.GetIfExistsAsync(KeyVaultExtensionSettings.WindowsExtensionName, cancellationToken: cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> existingUris = [];
        string? existingTypeHandlerVersion = null;
        if (existing.HasValue)
        {
            // NullableResponse<T>.Value isn't annotated to reflect that HasValue guarantees
            // non-null — the null-forgiving operator is the standard way to consume this SDK
            // pattern once HasValue has already been checked.
            var existingResource = existing.Value!;
            existingTypeHandlerVersion = existingResource.Data.TypeHandlerVersion;
            if (existingResource.Data.Settings is { } existingSettings)
            {
                existingUris = KeyVaultExtensionSettings.ParseObservedCertificates(ExtractSecretsManagementSettingsJson(existingSettings));
            }
        }

        existingUris = await KeyVaultExtensionSettings.PruneUnreachableObservedCertificatesAsync(secretClient, existingUris, cancellationToken).ConfigureAwait(false);
        var mergedUris = KeyVaultExtensionSettings.MergeObservedCertificate(existingUris, secretUri);
        var typeHandlerVersion = KeyVaultExtensionSettings.ResolveWindowsTypeHandlerVersion(supportsCurrentExtension, existingTypeHandlerVersion);

        var wholeSettings = new JsonObject
        {
            [KeyVaultExtensionSettings.SettingsKey] = JsonNode.Parse(KeyVaultExtensionSettings.BuildWindowsSecretsManagementSettingsJson(mergedUris, typeHandlerVersion))
        };

        var extensionData = new VirtualMachineExtensionData(location)
        {
            Publisher = KeyVaultExtensionSettings.Publisher,
            ExtensionType = KeyVaultExtensionSettings.WindowsExtensionType,
            TypeHandlerVersion = typeHandlerVersion,
            AutoUpgradeMinorVersion = true,
            EnableAutomaticUpgrade = true,
            ForceUpdateTag = KeyVaultExtensionSettings.NewForceUpdateTag(),
            Settings = BinaryData.FromString(wholeSettings.ToJsonString())
        };

        var extension = (await extensions
            .CreateOrUpdateAsync(WaitUntil.Completed, KeyVaultExtensionSettings.WindowsExtensionName, extensionData, cancellationToken)
            .ConfigureAwait(false)).Value;

        if (!string.Equals(extension.Data.ProvisioningState, "Succeeded", StringComparison.OrdinalIgnoreCase))
        {
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Azure Key Vault VM extension on Azure VM '{target.ResourceName}' did not reach a Succeeded provisioning state (was '{extension.Data.ProvisioningState}', typeHandlerVersion {typeHandlerVersion}).");
        }

        return null;
    }

    /// <summary>Extracts the raw <see cref="KeyVaultExtensionSettings.SettingsKey"/> sub-object's JSON text from a whole <c>VirtualMachineExtensionData.Settings</c> blob, or <c>null</c> if it can't be parsed.</summary>
    private static string? ExtractSecretsManagementSettingsJson(BinaryData wholeSettings)
    {
        try
        {
            var node = JsonNode.Parse(wholeSettings.ToString()) as JsonObject;
            return node?[KeyVaultExtensionSettings.SettingsKey]?.ToJsonString();
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Polls the run-command resource a few more times if its instance view isn't populated yet.
    /// Azure can mark a run-command resource's provisioning state Succeeded/Failed slightly before
    /// the instance view's exit code/output are actually written back — relying on the very first
    /// observation of that terminal state (whether from <see cref="DistributeAsync"/>'s normal
    /// <c>CreateOrUpdateAsync</c> return or its exception-catch follow-up GET) can race that gap
    /// and come back with a still-empty instance view, which <see cref="RunCommandResultMapper"/>
    /// would then misreport as "exited with code (none)" even though the script actually ran to
    /// completion (successfully or not).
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
