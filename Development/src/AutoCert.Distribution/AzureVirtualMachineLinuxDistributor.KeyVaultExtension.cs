using System.Text.Json.Nodes;

using Azure;
using Azure.Core;
using Azure.ResourceManager.Compute;
using Azure.Security.KeyVault.Secrets;

namespace AutoCert.Distribution;

public sealed partial class AzureVirtualMachineLinuxDistributor
{
    /// <summary>
    /// Ensures the Azure Key Vault VM extension (<c>KeyVaultForLinux</c>) exists on this VM and
    /// observes <paramref name="secretUri"/>, merging it into whatever certificates the extension
    /// already observes (never replacing them — a VM can host several certificates) and always
    /// bumping <c>forceUpdateTag</c> so a rotation on an already-observed certificate still gets a
    /// prompt re-sync check rather than waiting for the next scheduled poll. Before merging, prunes
    /// any already-observed certificate that no longer exists in the bot's own Key Vault. Unlike
    /// <see cref="AzureArcLinuxDistributor"/>'s Arc equivalent, no <c>authenticationSettings</c> is
    /// set — optional for a native VM using a system-assigned identity, per the extension's docs.
    /// Returns a failure <see cref="DistributionResult"/> if the extension doesn't reach a
    /// Succeeded provisioning state, or <c>null</c> on success.
    /// </summary>
    private static async Task<DistributionResult?> EnsureKeyVaultExtensionAsync(
        VirtualMachineResource vm,
        AzureLocation location,
        string secretUri,
        string? serviceUser,
        SecretClient secretClient,
        DistributionTarget target,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        var extensions = vm.GetVirtualMachineExtensions();

        var existing = await extensions.GetIfExistsAsync(KeyVaultExtensionSettings.LinuxExtensionName, cancellationToken: cancellationToken).ConfigureAwait(false);
        IReadOnlyList<KeyVaultExtensionSettings.LinuxObservedCertificate> existingCertificates = [];
        if (existing.HasValue)
        {
            // NullableResponse<T>.Value isn't annotated to reflect that HasValue guarantees
            // non-null — the null-forgiving operator is the standard way to consume this SDK
            // pattern once HasValue has already been checked.
            var existingResource = existing.Value!;
            if (existingResource.Data.Settings is { } existingSettings)
            {
                existingCertificates = KeyVaultExtensionSettings.ParseLinuxObservedCertificates(ExtractSecretsManagementSettingsJson(existingSettings));
            }
        }

        existingCertificates = await KeyVaultExtensionSettings.PruneUnreachableLinuxObservedCertificatesAsync(secretClient, existingCertificates, cancellationToken).ConfigureAwait(false);
        var mergedCertificates = KeyVaultExtensionSettings.MergeLinuxObservedCertificate(
            existingCertificates,
            new KeyVaultExtensionSettings.LinuxObservedCertificate(secretUri, serviceUser));

        var wholeSettings = new JsonObject
        {
            [KeyVaultExtensionSettings.SettingsKey] = JsonNode.Parse(KeyVaultExtensionSettings.BuildLinuxSecretsManagementSettingsJson(mergedCertificates))
        };

        var extensionData = new VirtualMachineExtensionData(location)
        {
            Publisher = KeyVaultExtensionSettings.Publisher,
            ExtensionType = KeyVaultExtensionSettings.LinuxExtensionType,
            TypeHandlerVersion = KeyVaultExtensionSettings.LinuxTypeHandlerVersion,
            AutoUpgradeMinorVersion = true,
            EnableAutomaticUpgrade = true,
            ForceUpdateTag = KeyVaultExtensionSettings.NewForceUpdateTag(),
            Settings = BinaryData.FromString(wholeSettings.ToJsonString())
        };

        var extension = (await extensions
            .CreateOrUpdateAsync(WaitUntil.Completed, KeyVaultExtensionSettings.LinuxExtensionName, extensionData, cancellationToken)
            .ConfigureAwait(false)).Value;

        if (!string.Equals(extension.Data.ProvisioningState, "Succeeded", StringComparison.OrdinalIgnoreCase))
        {
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Azure Key Vault VM extension on Azure VM '{target.ResourceName}' did not reach a Succeeded provisioning state (was '{extension.Data.ProvisioningState}').");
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
}
