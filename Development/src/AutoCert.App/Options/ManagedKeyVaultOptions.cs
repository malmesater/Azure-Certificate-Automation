namespace AutoCert.App.Options;

// One entry of AutoCertOptions.ManagedKeyVaultsJson — an additional, pre-existing Key Vault this
// bot fully manages certificates in. Fully resolved by deploy/bot/azuredeploy.bicep at deploy time
// (vault name, base URL, and ARM resource ID all precomputed there, the same way the home vault's
// own AutoCert__VaultBaseUrl/AutoCert__KeyVaultResourceId are), so nothing here needs runtime
// resolution against AzureEnvironment's per-cloud DNS suffixes.
public class ManagedKeyVaultOptions
{
    public required string Name { get; set; }

    public required string VaultBaseUrl { get; set; }

    public string? ResourceId { get; set; }
}
