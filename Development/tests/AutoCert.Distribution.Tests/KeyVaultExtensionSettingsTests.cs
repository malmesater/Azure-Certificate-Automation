using Xunit;

namespace AutoCert.Distribution.Tests;

public sealed class KeyVaultExtensionSettingsTests
{
    [Fact]
    public void BuildSecretUri_ReturnsVersionlessSecretsUri()
    {
        var uri = KeyVaultExtensionSettings.BuildSecretUri("my-vault", "example-com");

        Assert.Equal("https://my-vault.vault.azure.net/secrets/example-com", uri);
    }

    [Fact]
    public void MergeObservedCertificate_NewUri_IsAppended()
    {
        IReadOnlyList<string> existing = ["https://v.vault.azure.net/secrets/other-cert"];

        var merged = KeyVaultExtensionSettings.MergeObservedCertificate(existing, "https://v.vault.azure.net/secrets/example-com");

        Assert.Equal(2, merged.Count);
        Assert.Contains("https://v.vault.azure.net/secrets/other-cert", merged);
        Assert.Contains("https://v.vault.azure.net/secrets/example-com", merged);
    }

    [Fact]
    public void MergeObservedCertificate_AlreadyObservedUri_IsNotDuplicated()
    {
        IReadOnlyList<string> existing = ["https://v.vault.azure.net/secrets/example-com"];

        var merged = KeyVaultExtensionSettings.MergeObservedCertificate(existing, "https://v.vault.azure.net/secrets/example-com");

        Assert.Single(merged);
    }

    [Fact]
    public void MergeObservedCertificate_ExistingUriDifferentCase_IsTreatedAsAlreadyObserved()
    {
        IReadOnlyList<string> existing = ["https://v.vault.azure.net/secrets/Example-Com"];

        var merged = KeyVaultExtensionSettings.MergeObservedCertificate(existing, "https://v.vault.azure.net/secrets/example-com");

        Assert.Single(merged);
    }

    [Fact]
    public void MergeObservedCertificate_EmptyExisting_ReturnsSingleEntry()
    {
        var merged = KeyVaultExtensionSettings.MergeObservedCertificate([], "https://v.vault.azure.net/secrets/example-com");

        Assert.Single(merged);
        Assert.Equal("https://v.vault.azure.net/secrets/example-com", merged[0]);
    }

    [Fact]
    public void BuildWindowsSecretsManagementSettingsJson_IncludesObservedCertificatesAndFixedSettings()
    {
        var json = KeyVaultExtensionSettings.BuildWindowsSecretsManagementSettingsJson(["https://v.vault.azure.net/secrets/example-com"]);

        Assert.Contains("\"observedCertificates\"", json, StringComparison.Ordinal);
        Assert.Contains("https://v.vault.azure.net/secrets/example-com", json, StringComparison.Ordinal);
        Assert.Contains("\"certificateStoreName\":\"MY\"", json, StringComparison.Ordinal);
        Assert.Contains("\"certificateStoreLocation\":\"LocalMachine\"", json, StringComparison.Ordinal);
        Assert.Contains("\"linkOnRenewal\":true", json, StringComparison.Ordinal);
        Assert.Contains("\"requireInitialSync\":true", json, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseObservedCertificates_RoundTripsWhatWasBuilt()
    {
        var json = KeyVaultExtensionSettings.BuildWindowsSecretsManagementSettingsJson(
            ["https://v.vault.azure.net/secrets/example-com", "https://v.vault.azure.net/secrets/other-cert"]);

        var parsed = KeyVaultExtensionSettings.ParseObservedCertificates(json);

        Assert.Equal(2, parsed.Count);
        Assert.Contains("https://v.vault.azure.net/secrets/example-com", parsed);
        Assert.Contains("https://v.vault.azure.net/secrets/other-cert", parsed);
    }

    [Fact]
    public void ParseObservedCertificates_Null_ReturnsEmpty()
    {
        var parsed = KeyVaultExtensionSettings.ParseObservedCertificates(null);

        Assert.Empty(parsed);
    }

    [Fact]
    public void ParseObservedCertificates_Malformed_ReturnsEmpty()
    {
        var parsed = KeyVaultExtensionSettings.ParseObservedCertificates("{ not valid json");

        Assert.Empty(parsed);
    }

    [Fact]
    public void ParseObservedCertificates_MissingArray_ReturnsEmpty()
    {
        var parsed = KeyVaultExtensionSettings.ParseObservedCertificates("{ \"pollingIntervalInS\": \"3600\" }");

        Assert.Empty(parsed);
    }

    [Fact]
    public void NewForceUpdateTag_ReturnsDistinctValuesAcrossCalls()
    {
        var first = KeyVaultExtensionSettings.NewForceUpdateTag();
        var second = KeyVaultExtensionSettings.NewForceUpdateTag();

        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task PruneUnreachableObservedCertificatesAsync_EmptyList_ReturnsSameInstanceWithoutTouchingSecretClient()
    {
        // secretClient: null! is safe here — the empty-list short circuit must never dereference it.
        var result = await KeyVaultExtensionSettings.PruneUnreachableObservedCertificatesAsync(
            secretClient: null!,
            observedUris: [],
            cancellationToken: CancellationToken.None);

        Assert.Empty(result);
    }

    // ========================================================================
    // Linux (KeyVaultForLinux) equivalents
    // ========================================================================

    [Fact]
    public void BuildArcAuthenticationSettingsJson_ReturnsArcHimdsEndpoint()
    {
        var json = KeyVaultExtensionSettings.BuildArcAuthenticationSettingsJson();

        Assert.Contains("\"msiEndpoint\":\"http://localhost:40342/metadata/identity\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildArcWindowsAuthenticationSettingsJson_ReturnsFullArcTokenEndpoint()
    {
        var json = KeyVaultExtensionSettings.BuildArcWindowsAuthenticationSettingsJson();

        Assert.Contains("\"msiEndpoint\":\"http://localhost:40342/metadata/identity/oauth2/token\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildLinuxSecretsManagementSettingsJson_OmitsWindowsOnlyFields()
    {
        var json = KeyVaultExtensionSettings.BuildLinuxSecretsManagementSettingsJson(
            [new KeyVaultExtensionSettings.LinuxObservedCertificate("https://v.vault.azure.net/secrets/example-com", null)]);

        Assert.Contains("\"observedCertificates\"", json, StringComparison.Ordinal);
        Assert.Contains("https://v.vault.azure.net/secrets/example-com", json, StringComparison.Ordinal);
        Assert.Contains($"\"certificateStoreLocation\":\"{KeyVaultExtensionSettings.DefaultLinuxCertificateStoreLocation}\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("certificateStoreName", json, StringComparison.Ordinal);
        Assert.DoesNotContain("requireInitialSync", json, StringComparison.Ordinal);
        Assert.DoesNotContain("linkOnRenewal", json, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildLinuxSecretsManagementSettingsJson_WithServiceUser_IncludesAcl()
    {
        var json = KeyVaultExtensionSettings.BuildLinuxSecretsManagementSettingsJson(
            [new KeyVaultExtensionSettings.LinuxObservedCertificate("https://v.vault.azure.net/secrets/example-com", "www-data")]);

        Assert.Contains("\"acls\"", json, StringComparison.Ordinal);
        Assert.Contains("\"user\":\"www-data\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildLinuxSecretsManagementSettingsJson_WithoutServiceUser_OmitsAcls()
    {
        var json = KeyVaultExtensionSettings.BuildLinuxSecretsManagementSettingsJson(
            [new KeyVaultExtensionSettings.LinuxObservedCertificate("https://v.vault.azure.net/secrets/example-com", null)]);

        Assert.DoesNotContain("\"acls\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseLinuxObservedCertificates_RoundTripsUrlAndServiceUser()
    {
        var json = KeyVaultExtensionSettings.BuildLinuxSecretsManagementSettingsJson(
            [
                new KeyVaultExtensionSettings.LinuxObservedCertificate("https://v.vault.azure.net/secrets/example-com", "www-data"),
                new KeyVaultExtensionSettings.LinuxObservedCertificate("https://v.vault.azure.net/secrets/other-cert", null)
            ]);

        var parsed = KeyVaultExtensionSettings.ParseLinuxObservedCertificates(json);

        Assert.Equal(2, parsed.Count);
        Assert.Contains(parsed, c => c.SecretUri == "https://v.vault.azure.net/secrets/example-com" && c.ServiceUser == "www-data");
        Assert.Contains(parsed, c => c.SecretUri == "https://v.vault.azure.net/secrets/other-cert" && c.ServiceUser is null);
    }

    [Fact]
    public void ParseLinuxObservedCertificates_Null_ReturnsEmpty()
    {
        Assert.Empty(KeyVaultExtensionSettings.ParseLinuxObservedCertificates(null));
    }

    [Fact]
    public void ParseLinuxObservedCertificates_Malformed_ReturnsEmpty()
    {
        Assert.Empty(KeyVaultExtensionSettings.ParseLinuxObservedCertificates("{ not valid json"));
    }

    [Fact]
    public void MergeLinuxObservedCertificate_NewUri_IsAppended()
    {
        KeyVaultExtensionSettings.LinuxObservedCertificate[] existing =
            [new("https://v.vault.azure.net/secrets/other-cert", "www-data")];

        var merged = KeyVaultExtensionSettings.MergeLinuxObservedCertificate(
            existing, new KeyVaultExtensionSettings.LinuxObservedCertificate("https://v.vault.azure.net/secrets/example-com", "nginx"));

        Assert.Equal(2, merged.Count);
    }

    [Fact]
    public void MergeLinuxObservedCertificate_ExistingUri_ReplacesServiceUserRatherThanDuplicating()
    {
        // Unlike the Windows/string-based MergeObservedCertificate, this must actually refresh the
        // entry — an operator fixing a blank serviceUser after a "permission denied" reload failure
        // needs that fix to take effect on the very next distribution run, not be silently ignored
        // because a URI-only dedup check saw the certificate as "already observed".
        KeyVaultExtensionSettings.LinuxObservedCertificate[] existing =
            [new("https://v.vault.azure.net/secrets/example-com", null)];

        var merged = KeyVaultExtensionSettings.MergeLinuxObservedCertificate(
            existing, new KeyVaultExtensionSettings.LinuxObservedCertificate("https://v.vault.azure.net/secrets/example-com", "www-data"));

        var only = Assert.Single(merged);
        Assert.Equal("www-data", only.ServiceUser);
    }

    [Fact]
    public async Task PruneUnreachableLinuxObservedCertificatesAsync_EmptyList_ReturnsSameInstanceWithoutTouchingSecretClient()
    {
        var result = await KeyVaultExtensionSettings.PruneUnreachableLinuxObservedCertificatesAsync(
            secretClient: null!,
            observed: [],
            cancellationToken: CancellationToken.None);

        Assert.Empty(result);
    }

    // Windows build numbers: 2016 = 14393, 2019 = 17763, 2022 = 20348, 2025 = 26100.
    [Theory]
    [InlineData("10.0.20348.2227", true)]
    [InlineData("10.0.26100.1", true)]
    [InlineData("Microsoft Windows NT 10.0.20348.0", true)]
    [InlineData("10.0.17763.5329", false)]
    [InlineData("10.0.14393.6614", false)]
    public void SupportsWindowsCurrentExtension_FromBuildNumber(string osVersion, bool expected)
        => Assert.Equal(expected, KeyVaultExtensionSettings.SupportsWindowsCurrentExtension(osVersion));

    [Theory]
    [InlineData("Windows Server 2022 Datacenter", true)]
    [InlineData("2025-datacenter-azure-edition", true)]
    [InlineData("Windows Server 2019 Datacenter", false)]
    [InlineData("2016-Datacenter", false)]
    [InlineData("Windows Server 2012 R2 Datacenter", false)]
    public void SupportsWindowsCurrentExtension_FromServerYear(string name, bool expected)
        => Assert.Equal(expected, KeyVaultExtensionSettings.SupportsWindowsCurrentExtension(name));

    [Fact]
    public void SupportsWindowsCurrentExtension_BuildNumberWinsOverName()
        => Assert.False(KeyVaultExtensionSettings.SupportsWindowsCurrentExtension("Windows Server 2022 Datacenter", "10.0.17763.1"));

    [Fact]
    public void SupportsWindowsCurrentExtension_NothingIdentifiable_ReturnsNull()
    {
        Assert.Null(KeyVaultExtensionSettings.SupportsWindowsCurrentExtension());
        Assert.Null(KeyVaultExtensionSettings.SupportsWindowsCurrentExtension(null, "", "windows"));
    }

    [Theory]
    [InlineData(true, null, "4.0")]
    [InlineData(false, null, "3.0")]
    [InlineData(null, null, "3.0")]
    [InlineData(null, "3.0", "3.0")]
    [InlineData(true, "3.0", "4.0")]
    // Azure rejects a downgrade, so an extension already on 4.x stays there.
    [InlineData(false, "4.0", "4.0")]
    [InlineData(null, "4.1", "4.0")]
    public void ResolveWindowsTypeHandlerVersion_PicksVersionAndNeverDowngrades(bool? supportsCurrent, string? existing, string expected)
        => Assert.Equal(expected, KeyVaultExtensionSettings.ResolveWindowsTypeHandlerVersion(supportsCurrent, existing));

    [Fact]
    public void BuildWindowsSecretsManagementSettingsJson_Current_UsesObjectEntriesAndNoRemovedSettings()
    {
        var json = KeyVaultExtensionSettings.BuildWindowsSecretsManagementSettingsJson(
            ["https://v.vault.azure.net/secrets/example-com"],
            KeyVaultExtensionSettings.WindowsCurrentTypeHandlerVersion);

        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!;
        var entry = node["observedCertificates"]![0]!;

        Assert.Equal("https://v.vault.azure.net/secrets/example-com", (string?)entry["url"]);
        Assert.Equal("MY", (string?)entry["certificateStoreName"]);
        Assert.Equal("LocalMachine", (string?)entry["certificateStoreLocation"]);
        Assert.Null(node["linkOnRenewal"]);
        Assert.Null(node["requireInitialSync"]);
    }

    [Fact]
    public void ParseObservedCertificates_RoundTripsBothSchemas()
    {
        string[] uris = ["https://v.vault.azure.net/secrets/a", "https://v.vault.azure.net/secrets/b"];

        foreach (var version in new[] { KeyVaultExtensionSettings.WindowsLegacyTypeHandlerVersion, KeyVaultExtensionSettings.WindowsCurrentTypeHandlerVersion })
        {
            var json = KeyVaultExtensionSettings.BuildWindowsSecretsManagementSettingsJson(uris, version);

            Assert.Equal(uris, KeyVaultExtensionSettings.ParseObservedCertificates(json));
        }
    }
}
