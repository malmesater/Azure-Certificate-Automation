using System.Collections.Concurrent;

using AutoCert.App.Options;

using Azure.Core;
using Azure.Security.KeyVault.Certificates;
using Azure.Security.KeyVault.Secrets;

using Microsoft.Extensions.Options;

namespace AutoCert.App.Infrastructure;

/// <summary>One vault this bot can fully manage certificates in — the home vault or one of AutoCertOptions.ManagedKeyVaults.</summary>
public sealed class KeyVaultReference
{
    public required string Name { get; init; }

    public required Uri VaultBaseUrl { get; init; }

    /// <summary>ARM resource ID, when known — needed by distributors that reference the vault by resource ID (e.g. App Service's KeyVaultId).</summary>
    public string? ResourceId { get; init; }
}

/// <summary>
/// Resolves every vault this bot fully manages certificates in — its own home vault
/// (<see cref="AutoCertOptions.VaultBaseUrl"/>) plus every entry in
/// <see cref="AutoCertOptions.ManagedKeyVaults"/> — and hands out a cached
/// <see cref="CertificateClient"/>/<see cref="SecretClient"/> pair per vault, all built from the
/// same shared managed-identity credential (RBAC, granted per vault by
/// deploy/bot/azuredeploy.bicep, is what actually differs between vaults).
/// </summary>
public sealed class KeyVaultRegistry
{
    private readonly TokenCredential _credential;
    private readonly ConcurrentDictionary<string, (CertificateClient Certificates, SecretClient Secrets)> _clients = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyList<KeyVaultReference> _vaults;

    public KeyVaultRegistry(IOptions<AutoCertOptions> options, TokenCredential credential)
    {
        _credential = credential;

        var value = options.Value;
        var homeUri = new Uri(value.VaultBaseUrl);

        Home = new KeyVaultReference
        {
            Name = homeUri.Host.Split('.')[0],
            VaultBaseUrl = homeUri,
            ResourceId = value.KeyVaultResourceId
        };

        _vaults = new[] { Home }
            .Concat(value.ManagedKeyVaults.Select(vault => new KeyVaultReference
            {
                Name = vault.Name,
                VaultBaseUrl = new Uri(vault.VaultBaseUrl),
                ResourceId = vault.ResourceId
            }))
            .ToArray();
    }

    /// <summary>The vault this bot was deployed against — where Entra credentials and DNS-provider secrets always live, regardless of how many managed vaults are configured.</summary>
    public KeyVaultReference Home { get; }

    /// <summary>Every vault this bot fully manages certificates in, home vault first.</summary>
    public IReadOnlyList<KeyVaultReference> GetAll() => _vaults;

    public KeyVaultReference? Find(string vaultName) =>
        _vaults.FirstOrDefault(vault => string.Equals(vault.Name, vaultName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Cached <see cref="CertificateClient"/>/<see cref="SecretClient"/> pair for the named vault. Throws when <paramref name="vaultName"/> isn't configured.</summary>
    public (CertificateClient Certificates, SecretClient Secrets) GetClients(string vaultName)
    {
        var vault = Find(vaultName)
            ?? throw new InvalidOperationException($"Key Vault '{vaultName}' is not configured for this bot (see settings/default.settings.json's managedKeyVaults).");

        return _clients.GetOrAdd(vault.Name, _ => (
            new CertificateClient(vault.VaultBaseUrl, _credential),
            new SecretClient(vault.VaultBaseUrl, _credential)));
    }

    public (CertificateClient Certificates, SecretClient Secrets) GetHomeClients() => GetClients(Home.Name);
}
