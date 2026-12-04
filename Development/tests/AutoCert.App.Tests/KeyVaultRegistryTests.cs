using AutoCert.App.Infrastructure;
using AutoCert.App.Options;

using Azure.Core;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class KeyVaultRegistryTests
{
    [Fact]
    public void GetAll_ReturnsHomeVaultFirstThenManagedVaults()
    {
        var registry = CreateRegistry();

        var vaults = registry.GetAll();

        Assert.Equal(3, vaults.Count);
        Assert.Equal("contoso-kv-home", vaults[0].Name);
        Assert.Equal("contoso-kv-home", registry.Home.Name);
        Assert.Equal(["contoso-kv-home", "kv-team-a", "kv-team-b"], vaults.Select(v => v.Name));
    }

    [Fact]
    public void Find_IsCaseInsensitive()
    {
        var registry = CreateRegistry();

        var vault = registry.Find("KV-TEAM-A");

        Assert.NotNull(vault);
        Assert.Equal("kv-team-a", vault.Name);
    }

    [Fact]
    public void Find_WithUnknownVault_ReturnsNull()
    {
        var registry = CreateRegistry();

        Assert.Null(registry.Find("kv-does-not-exist"));
    }

    [Fact]
    public void GetClients_WithUnknownVault_Throws()
    {
        var registry = CreateRegistry();

        Assert.Throws<InvalidOperationException>(() => registry.GetClients("kv-does-not-exist"));
    }

    [Fact]
    public void GetClients_CalledTwiceForSameVault_ReturnsSameCachedClients()
    {
        var registry = CreateRegistry();

        var first = registry.GetClients("kv-team-a");
        var second = registry.GetClients("kv-team-a");

        Assert.Same(first.Certificates, second.Certificates);
        Assert.Same(first.Secrets, second.Secrets);
    }

    [Fact]
    public void GetHomeClients_ResolvesTheHomeVault()
    {
        var registry = CreateRegistry();

        var home = registry.GetHomeClients();
        var byName = registry.GetClients("contoso-kv-home");

        Assert.Same(home.Certificates, byName.Certificates);
    }

    private static KeyVaultRegistry CreateRegistry()
    {
        var options = new AutoCertOptions
        {
            VaultBaseUrl = "https://contoso-kv-home.vault.azure.net/",
            KeyVaultResourceId = "/subscriptions/sub/resourceGroups/rg/providers/Microsoft.KeyVault/vaults/contoso-kv-home",
            SelfResourceId = "/subscriptions/sub/resourceGroups/rg/providers/Microsoft.Web/sites/app",
            ManagedKeyVaults =
            [
                new ManagedKeyVaultOptions
                {
                    Name = "kv-team-a",
                    VaultBaseUrl = "https://kv-team-a.vault.azure.net/",
                    ResourceId = "/subscriptions/sub/resourceGroups/rg-a/providers/Microsoft.KeyVault/vaults/kv-team-a"
                },
                new ManagedKeyVaultOptions
                {
                    Name = "kv-team-b",
                    VaultBaseUrl = "https://kv-team-b.vault.azure.net/"
                }
            ]
        };

        return new KeyVaultRegistry(Microsoft.Extensions.Options.Options.Create(options), new FakeTokenCredential());
    }

    private sealed class FakeTokenCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
            => new("fake-token", DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
            => new(GetToken(requestContext, cancellationToken));
    }
}
