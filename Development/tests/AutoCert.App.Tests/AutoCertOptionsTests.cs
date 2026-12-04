using AutoCert.App.Options;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class AutoCertOptionsTests
{
    private static AutoCertOptions CreateOptions() => new()
    {
        VaultBaseUrl = "https://example.vault.azure.net/",
        SelfResourceId = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg/providers/Microsoft.Web/sites/site"
    };

    // Regression: this used to assert Empty, which made every CA that doesn't use External Account
    // Binding (Let's Encrypt and most public CAs) fail issuance with "No ACME account is configured"
    // and no way to fix it from the Settings page — EAB credentials were the only thing that could
    // ever produce an account. An EAB-less account is the correct default, not an empty list.
    [Fact]
    public void EffectiveAccounts_WithNoAccountsAndNoLegacyEab_SynthesizesOneDefaultAccountWithoutEab()
    {
        var options = CreateOptions();

        var account = Assert.Single(options.EffectiveAccounts);

        Assert.Equal("legacy", account.Id);
        Assert.True(account.IsDefault);
        Assert.Null(account.KeyId);
        Assert.Null(account.HmacKey);
    }

    [Fact]
    public void EffectiveAccounts_WithLegacyEabOnly_SynthesizesOneDefaultAccount()
    {
        var options = CreateOptions();
        options.ExternalAccountBinding = new ExternalAccountBindingOptions { KeyId = "kid-123", HmacKey = "secret", Algorithm = "HS384" };

        var account = Assert.Single(options.EffectiveAccounts);

        Assert.Equal("legacy", account.Id);
        Assert.True(account.IsDefault);
        Assert.Equal("kid-123", account.KeyId);
        Assert.Equal("secret", account.HmacKey);
        Assert.Equal("HS384", account.Algorithm);
    }

    [Fact]
    public void EffectiveAccounts_WithConfiguredAccounts_IgnoresLegacyEab()
    {
        var options = CreateOptions();
        options.ExternalAccountBinding = new ExternalAccountBindingOptions { KeyId = "legacy-kid", HmacKey = "legacy-secret" };
        options.Accounts =
        [
            new AcmeAccountOptions { Id = "rsa-dv", KeyId = "rsa-dv-kid", HmacKey = "rsa-dv-secret", IsDefault = true },
            new AcmeAccountOptions { Id = "rsa-ov", KeyId = "rsa-ov-kid", HmacKey = "rsa-ov-secret" }
        ];

        Assert.Equal(2, options.EffectiveAccounts.Count);
        Assert.DoesNotContain(options.EffectiveAccounts, a => a.Id == "legacy");
    }

    [Fact]
    public void GetAccountOrDefault_WithMatchingId_ReturnsThatAccount()
    {
        var options = CreateOptions();
        options.Accounts =
        [
            new AcmeAccountOptions { Id = "rsa-dv", IsDefault = true },
            new AcmeAccountOptions { Id = "rsa-ov" }
        ];

        var account = options.GetAccountOrDefault("rsa-ov");

        Assert.Equal("rsa-ov", account?.Id);
    }

    [Fact]
    public void GetAccountOrDefault_WithIdCasingMismatch_StillResolves()
    {
        var options = CreateOptions();
        options.Accounts = [new AcmeAccountOptions { Id = "rsa-ov" }];

        var account = options.GetAccountOrDefault("RSA-OV");

        Assert.Equal("rsa-ov", account?.Id);
    }

    [Fact]
    public void GetAccountOrDefault_WithNullId_ReturnsTheDefaultAccount()
    {
        var options = CreateOptions();
        options.Accounts =
        [
            new AcmeAccountOptions { Id = "rsa-dv" },
            new AcmeAccountOptions { Id = "rsa-ov", IsDefault = true }
        ];

        var account = options.GetAccountOrDefault(null);

        Assert.Equal("rsa-ov", account?.Id);
    }

    [Fact]
    public void GetAccountOrDefault_WithUnknownIdAndNoDefaultFlagged_FallsBackToFirstAccount()
    {
        var options = CreateOptions();
        options.Accounts =
        [
            new AcmeAccountOptions { Id = "rsa-dv" },
            new AcmeAccountOptions { Id = "rsa-ov" }
        ];

        var account = options.GetAccountOrDefault("does-not-exist");

        Assert.Equal("rsa-dv", account?.Id);
    }

    // Previously asserted null, which is what surfaced as AcmeClientFactory's "No ACME account is
    // configured" on every EAB-less CA — see EffectiveAccounts_WithNoAccountsAndNoLegacyEab_… above.
    [Fact]
    public void GetAccountOrDefault_WithNoAccountsConfigured_ReturnsTheSynthesizedEablessAccount()
    {
        var options = CreateOptions();

        var account = options.GetAccountOrDefault(null);

        Assert.NotNull(account);
        Assert.Equal("legacy", account.Id);
        Assert.Null(account.KeyId);
    }

    [Fact]
    public void IsFeatureEnabled_WithNoFeatureFlagsConfigured_ReturnsFalse()
    {
        var options = CreateOptions();

        Assert.False(options.IsFeatureEnabled("SomeCapability"));
    }

    [Fact]
    public void IsFeatureEnabled_WithFlagUnset_ReturnsFalse()
    {
        var options = CreateOptions();
        options.FeatureFlags = new Dictionary<string, bool> { ["OtherCapability"] = true };

        Assert.False(options.IsFeatureEnabled("SomeCapability"));
    }

    [Fact]
    public void IsFeatureEnabled_WithFlagSetTrue_ReturnsTrue()
    {
        var options = CreateOptions();
        options.FeatureFlags = new Dictionary<string, bool> { ["SomeCapability"] = true };

        Assert.True(options.IsFeatureEnabled("SomeCapability"));
    }

    [Fact]
    public void IsFeatureEnabled_WithFlagSetFalse_ReturnsFalse()
    {
        var options = CreateOptions();
        options.FeatureFlags = new Dictionary<string, bool> { ["SomeCapability"] = false };

        Assert.False(options.IsFeatureEnabled("SomeCapability"));
    }
}
