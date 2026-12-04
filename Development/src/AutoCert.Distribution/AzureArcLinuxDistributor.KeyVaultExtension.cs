using Azure;
using Azure.Core;
using Azure.ResourceManager.HybridCompute;
using Azure.ResourceManager.HybridCompute.Models;
using Azure.Security.KeyVault.Secrets;

namespace AutoCert.Distribution;

public sealed partial class AzureArcLinuxDistributor
{
    /// <summary>
    /// Ensures the Azure Key Vault VM extension (<c>KeyVaultForLinux</c>) exists on this machine
    /// and observes <paramref name="secretUri"/>, merging it into whatever certificates the
    /// extension already observes (never replacing them — a machine can host several
    /// certificates) and always bumping <c>forceUpdateTag</c> so a rotation on an already-observed
    /// certificate still gets a prompt re-sync check rather than waiting for the next scheduled
    /// poll. Before merging, prunes any already-observed certificate that no longer exists in the
    /// bot's own Key Vault — see <see cref="KeyVaultExtensionSettings.PruneUnreachableLinuxObservedCertificatesAsync"/>.
    /// Sets <c>authenticationSettings</c> to the Arc-specific HIMDS endpoint, required for any
    /// Arc-enabled machine per the extension's docs (native Azure VMs with a system-assigned
    /// identity omit it — see <see cref="AzureVirtualMachineLinuxDistributor"/>). Returns a failure
    /// <see cref="DistributionResult"/> if the extension doesn't reach a Succeeded provisioning
    /// state, or <c>null</c> on success.
    /// </summary>
    private static async Task<DistributionResult?> EnsureKeyVaultExtensionAsync(
        HybridComputeMachineResource machine,
        AzureLocation location,
        string secretUri,
        string? serviceUser,
        SecretClient secretClient,
        DistributionTarget target,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        var extensions = machine.GetHybridComputeMachineExtensions();

        var existing = await extensions.GetIfExistsAsync(KeyVaultExtensionSettings.LinuxExtensionName, cancellationToken: cancellationToken).ConfigureAwait(false);
        IReadOnlyList<KeyVaultExtensionSettings.LinuxObservedCertificate> existingCertificates = [];
        if (existing.HasValue)
        {
            // NullableResponse<T>.Value isn't annotated to reflect that HasValue guarantees
            // non-null — the null-forgiving operator is the standard way to consume this SDK
            // pattern once HasValue has already been checked.
            var existingResource = existing.Value!;
            if (existingResource.Data.Properties?.Settings is { } existingSettings
                && existingSettings.TryGetValue(KeyVaultExtensionSettings.SettingsKey, out var existingInner))
            {
                existingCertificates = KeyVaultExtensionSettings.ParseLinuxObservedCertificates(existingInner.ToString());
            }
        }

        existingCertificates = await KeyVaultExtensionSettings.PruneUnreachableLinuxObservedCertificatesAsync(secretClient, existingCertificates, cancellationToken).ConfigureAwait(false);
        var mergedCertificates = KeyVaultExtensionSettings.MergeLinuxObservedCertificate(
            existingCertificates,
            new KeyVaultExtensionSettings.LinuxObservedCertificate(secretUri, serviceUser));
        var innerJson = KeyVaultExtensionSettings.BuildLinuxSecretsManagementSettingsJson(mergedCertificates);

        var properties = new MachineExtensionProperties
        {
            Publisher = KeyVaultExtensionSettings.Publisher,
            MachineExtensionPropertiesType = KeyVaultExtensionSettings.LinuxExtensionType,
            TypeHandlerVersion = KeyVaultExtensionSettings.LinuxTypeHandlerVersion,
            AutoUpgradeMinorVersion = true,
            EnableAutomaticUpgrade = true,
            ForceUpdateTag = KeyVaultExtensionSettings.NewForceUpdateTag()
        };
        properties.Settings[KeyVaultExtensionSettings.SettingsKey] = BinaryData.FromString(innerJson);
        properties.Settings["authenticationSettings"] = BinaryData.FromString(KeyVaultExtensionSettings.BuildArcAuthenticationSettingsJson());

        var extensionData = new HybridComputeMachineExtensionData(location) { Properties = properties };

        var extension = (await extensions
            .CreateOrUpdateAsync(WaitUntil.Completed, KeyVaultExtensionSettings.LinuxExtensionName, extensionData, cancellationToken)
            .ConfigureAwait(false)).Value;

        var provisioningState = extension.Data.Properties?.ProvisioningState;
        if (!string.Equals(provisioningState, "Succeeded", StringComparison.OrdinalIgnoreCase))
        {
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Azure Key Vault VM extension on Arc machine '{target.ResourceName}' did not reach a Succeeded provisioning state (was '{provisioningState}').");
        }

        return null;
    }
}
