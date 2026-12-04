using Azure;
using Azure.Core;
using Azure.ResourceManager.HybridCompute;
using Azure.ResourceManager.HybridCompute.Models;
using Azure.Security.KeyVault.Secrets;

namespace AutoCert.Distribution;

public sealed partial class AzureArcWindowsDistributor
{
    /// <summary>
    /// Ensures the Azure Key Vault VM extension exists on this machine and observes
    /// <paramref name="secretUri"/>, merging it into whatever certificates the extension already
    /// observes (never replacing them — a machine can host several certificates) and always
    /// bumping <c>forceUpdateTag</c> so a rotation on an already-observed certificate still gets a
    /// prompt re-sync check rather than waiting for the next scheduled poll. Before merging, prunes
    /// any already-observed certificate that no longer exists in the bot's own Key Vault — see
    /// <see cref="KeyVaultExtensionSettings.PruneUnreachableObservedCertificatesAsync"/> — since a
    /// single stale entry left behind by a deleted/renamed/revoked certificate otherwise blocks
    /// delivery of every certificate on the machine, not just the stale one. Returns a failure
    /// <see cref="DistributionResult"/> if the extension doesn't reach a Succeeded provisioning
    /// state, or <c>null</c> on success.
    /// </summary>
    private static async Task<DistributionResult?> EnsureKeyVaultExtensionAsync(
        HybridComputeMachineResource machine,
        AzureLocation location,
        string secretUri,
        bool? supportsCurrentExtension,
        SecretClient secretClient,
        DistributionTarget target,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        var extensions = machine.GetHybridComputeMachineExtensions();

        var existing = await extensions.GetIfExistsAsync(KeyVaultExtensionSettings.WindowsExtensionName, cancellationToken: cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> existingUris = [];
        string? existingTypeHandlerVersion = null;
        if (existing.HasValue)
        {
            // NullableResponse<T>.Value isn't annotated to reflect that HasValue guarantees
            // non-null — the null-forgiving operator is the standard way to consume this SDK
            // pattern once HasValue has already been checked.
            var existingResource = existing.Value!;
            existingTypeHandlerVersion = existingResource.Data.Properties?.TypeHandlerVersion;
            if (existingResource.Data.Properties?.Settings is { } existingSettings
                && existingSettings.TryGetValue(KeyVaultExtensionSettings.SettingsKey, out var existingInner))
            {
                existingUris = KeyVaultExtensionSettings.ParseObservedCertificates(existingInner.ToString());
            }
        }

        existingUris = await KeyVaultExtensionSettings.PruneUnreachableObservedCertificatesAsync(secretClient, existingUris, cancellationToken).ConfigureAwait(false);
        var mergedUris = KeyVaultExtensionSettings.MergeObservedCertificate(existingUris, secretUri);
        var typeHandlerVersion = KeyVaultExtensionSettings.ResolveWindowsTypeHandlerVersion(supportsCurrentExtension, existingTypeHandlerVersion);
        var innerJson = KeyVaultExtensionSettings.BuildWindowsSecretsManagementSettingsJson(mergedUris, typeHandlerVersion);

        var properties = new MachineExtensionProperties
        {
            Publisher = KeyVaultExtensionSettings.Publisher,
            MachineExtensionPropertiesType = KeyVaultExtensionSettings.WindowsExtensionType,
            TypeHandlerVersion = typeHandlerVersion,
            AutoUpgradeMinorVersion = true,
            EnableAutomaticUpgrade = true,
            ForceUpdateTag = KeyVaultExtensionSettings.NewForceUpdateTag()
        };
        properties.Settings[KeyVaultExtensionSettings.SettingsKey] = BinaryData.FromString(innerJson);
        // Arc has no Azure IMDS endpoint; without this the extension cannot get a token — see the builder's remarks.
        properties.Settings["authenticationSettings"] = BinaryData.FromString(KeyVaultExtensionSettings.BuildArcWindowsAuthenticationSettingsJson());

        var extensionData = new HybridComputeMachineExtensionData(location) { Properties = properties };

        var extension = (await extensions
            .CreateOrUpdateAsync(WaitUntil.Completed, KeyVaultExtensionSettings.WindowsExtensionName, extensionData, cancellationToken)
            .ConfigureAwait(false)).Value;

        var provisioningState = extension.Data.Properties?.ProvisioningState;
        if (!string.Equals(provisioningState, "Succeeded", StringComparison.OrdinalIgnoreCase))
        {
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Azure Key Vault VM extension on Arc machine '{target.ResourceName}' did not reach a Succeeded provisioning state (was '{provisioningState}', typeHandlerVersion {typeHandlerVersion}).");
        }

        return null;
    }
}
