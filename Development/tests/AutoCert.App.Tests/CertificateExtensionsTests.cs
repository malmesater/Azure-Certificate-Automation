using System.Text.Json;

using AutoCert.App.Extensions;
using AutoCert.App.Models;

using Azure.Security.KeyVault.Certificates;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class CertificateExtensionsTests
{
    private static readonly Uri s_endpoint = new("https://acme-v02.api.letsencrypt.org/directory");

    [Fact]
    public void IsIssuedByAutoCert_WithMetadataTag_ReturnsTrue()
    {
        var properties = CreateCertificateProperties(("AutoCert", """{"endpoint":"acme-v02.api.letsencrypt.org"}"""));

        Assert.True(properties.IsIssuedByAutoCert());
    }

    [Fact]
    public void IsIssuedByAutoCert_WithLegacyAutoCertRenewerMetadataTag_ReturnsTrue()
    {
        var properties = CreateCertificateProperties(("AutoCertRenewer", """{"endpoint":"acme-v02.api.letsencrypt.org"}"""));

        Assert.True(properties.IsIssuedByAutoCert());
    }

    [Fact]
    public void IsIssuedByAutoCert_WithLegacyIssuerTag_ReturnsTrue()
    {
        var properties = CreateCertificateProperties(("Issuer", "AutoCertRenewer"));

        Assert.True(properties.IsIssuedByAutoCert());
    }

    [Fact]
    public void IsIssuedByAutoCert_WithNonAutoCertLegacyIssuerTag_ReturnsFalse()
    {
        var properties = CreateCertificateProperties(("Issuer", "Other"));

        Assert.False(properties.IsIssuedByAutoCert());
    }

    [Theory]
    [InlineData("""{"endpoint":"acme-v02.api.letsencrypt.org"}""")]
    [InlineData("""{"endpoint":"https://acme-v02.api.letsencrypt.org/directory"}""")]
    public void IsSameEndpoint_WithMetadataEndpoint_ReturnsTrue(string metadata)
    {
        var properties = CreateCertificateProperties(("AutoCert", metadata));

        Assert.True(properties.IsSameEndpoint(s_endpoint));
    }

    [Fact]
    public void IsSameEndpoint_WithInvalidMetadataJson_FallsBackToLegacyEndpointTag()
    {
        var properties = CreateCertificateProperties(
            ("AutoCert", "{"),
            ("Issuer", "AutoCertRenewer"),
            ("Endpoint", "https://acme-v02.api.letsencrypt.org/directory"));

        Assert.True(properties.IsSameEndpoint(s_endpoint));
    }

    [Fact]
    public void IsSameEndpoint_WithLegacyAutoCertRenewerMetadataTag_ReturnsTrue()
    {
        var properties = CreateCertificateProperties(("AutoCertRenewer", """{"endpoint":"acme-v02.api.letsencrypt.org"}"""));

        Assert.True(properties.IsSameEndpoint(s_endpoint));
    }

    [Fact]
    public void TryGetCertificateId_WithCertificateIdInMetadata_ReturnsTrue()
    {
        var properties = CreateCertificateProperties(("AutoCert", """{"certificateId":"abc123"}"""));

        var result = properties.TryGetCertificateId(out var certificateId);

        Assert.True(result);
        Assert.Equal("abc123", certificateId);
    }

    [Fact]
    public void SetCertificateId_WithExistingMetadata_PreservesEndpointAndDnsProvider()
    {
        var tags = new Dictionary<string, string>
        {
            ["AutoCert"] = """{"endpoint":"acme-v02.api.letsencrypt.org","dnsProvider":"Azure DNS"}"""
        };

        tags.SetCertificateId("cert-id");

        var properties = CreateCertificateProperties(tags.Select(x => (x.Key, x.Value)).ToArray());

        Assert.True(properties.TryGetCertificateId(out var certificateId));
        Assert.Equal("cert-id", certificateId);
        Assert.True(properties.IsSameEndpoint(s_endpoint));
    }

    [Fact]
    public void IsRotationEnabled_WithNoMetadata_ReturnsTrue()
    {
        var properties = CreateCertificateProperties();

        Assert.True(properties.IsRotationEnabled());
    }

    [Fact]
    public void IsRotationEnabled_WithRotationEnabledFalseInMetadata_ReturnsFalse()
    {
        var properties = CreateCertificateProperties(("AutoCert", """{"rotationEnabled":false}"""));

        Assert.False(properties.IsRotationEnabled());
    }

    [Fact]
    public void UpdateCertificateMetadata_DisablingRotation_IsReadBackAsDisabled()
    {
        var tags = new Dictionary<string, string>
        {
            ["AutoCert"] = """{"endpoint":"acme-v02.api.letsencrypt.org","dnsProvider":"Azure DNS"}"""
        };

        tags.UpdateCertificateMetadata("Cloudflare", rotationEnabled: false);

        var properties = CreateCertificateProperties(tags.Select(x => (x.Key, x.Value)).ToArray());

        Assert.False(properties.IsRotationEnabled());
        Assert.True(properties.IsSameEndpoint(s_endpoint));

        var policy = CreateCertificate(tags).ToCertificatePolicyItem("test-vault");
        Assert.Equal("Cloudflare", policy.DnsProviderName);
    }

    [Fact]
    public void UpdateCertificateMetadata_ReEnablingRotation_OmitsRotationEnabledFromMetadata()
    {
        var tags = new Dictionary<string, string>
        {
            ["AutoCert"] = """{"rotationEnabled":false}"""
        };

        tags.UpdateCertificateMetadata("Azure DNS", rotationEnabled: true);

        using var metadata = JsonDocument.Parse(tags["AutoCert"]);
        Assert.False(metadata.RootElement.TryGetProperty("rotationEnabled", out _));
    }

    [Fact]
    public void UpdateCertificateMetadata_WithAcmeAccountId_IsReadBackByGetAcmeAccountId()
    {
        // The case this exists for: a certificate not originally issued by AutoCert (no
        // AutoCert tag at all yet) being adopted into automation via the "edit settings"
        // flow, picking which configured ACME account should renew it.
        var tags = new Dictionary<string, string>();

        tags.UpdateCertificateMetadata("Azure DNS", rotationEnabled: true, acmeAccountId: "example-rsa-ov");

        var properties = CreateCertificateProperties(tags.Select(x => (x.Key, x.Value)).ToArray());

        Assert.Equal("example-rsa-ov", properties.GetAcmeAccountId());
    }

    [Fact]
    public void UpdateCertificateMetadata_WithBlankAcmeAccountId_ClearsExistingAccount()
    {
        var tags = new Dictionary<string, string>
        {
            ["AutoCert"] = """{"acmeAccountId":"example-rsa-ov"}"""
        };

        tags.UpdateCertificateMetadata("Azure DNS", rotationEnabled: true, acmeAccountId: null);

        var properties = CreateCertificateProperties(tags.Select(x => (x.Key, x.Value)).ToArray());

        Assert.Null(properties.GetAcmeAccountId());
    }

    [Fact]
    public void ToCertificateTags_TrimsCustomTagsAndSkipsReservedAutoCertTag()
    {
        var policy = CreatePolicy(profile: null);
        policy.Tags = new Dictionary<string, string>
        {
            [" environment "] = " production ",
            ["AutoCert"] = "user supplied"
        };

        var tags = policy.ToCertificateTags(s_endpoint);

        Assert.Equal("production", tags["environment"]);
        Assert.Contains("AutoCert", tags.Keys);
        Assert.DoesNotContain("user supplied", tags.Values);
    }

    [Fact]
    public void ToCertificateTags_WithProfile_StoresProfileInMetadata()
    {
        var policy = CreatePolicy(profile: " tlsserver ");

        var tags = policy.ToCertificateTags(s_endpoint);

        using var metadata = JsonDocument.Parse(tags["AutoCert"]);
        Assert.Equal("tlsserver", metadata.RootElement.GetProperty("profile").GetString());
    }

    [Fact]
    public void ToCertificateTags_WithoutProfile_OmitsProfileFromMetadata()
    {
        var policy = CreatePolicy(profile: null);

        var tags = policy.ToCertificateTags(s_endpoint);

        using var metadata = JsonDocument.Parse(tags["AutoCert"]);
        Assert.False(metadata.RootElement.TryGetProperty("profile", out _));
    }

    [Fact]
    public void ToCertificatePolicyItem_WithProfileMetadata_RestoresProfile()
    {
        var tags = CreatePolicy(profile: "tlsserver").ToCertificateTags(s_endpoint);
        var certificate = CreateCertificate(tags);

        var policy = certificate.ToCertificatePolicyItem("test-vault");

        Assert.Equal("tlsserver", policy.Profile);
    }

    [Fact]
    public void SetCertificateId_PreservesProfileMetadata()
    {
        var tags = CreatePolicy(profile: "tlsserver").ToCertificateTags(s_endpoint);

        tags.SetCertificateId("certificate-id");

        using var metadata = JsonDocument.Parse(tags["AutoCert"]);
        Assert.Equal("tlsserver", metadata.RootElement.GetProperty("profile").GetString());
        Assert.Equal("certificate-id", metadata.RootElement.GetProperty("certificateId").GetString());
    }

    [Fact]
    public void ToCertificateTags_WithAcmeAccountId_StoresAcmeAccountIdInMetadata()
    {
        var policy = CreatePolicy(profile: null, acmeAccountId: " example-rsa-dv ");

        var tags = policy.ToCertificateTags(s_endpoint);

        using var metadata = JsonDocument.Parse(tags["AutoCert"]);
        Assert.Equal("example-rsa-dv", metadata.RootElement.GetProperty("acmeAccountId").GetString());
    }

    [Fact]
    public void ToCertificateTags_WithoutAcmeAccountId_OmitsAcmeAccountIdFromMetadata()
    {
        var policy = CreatePolicy(profile: null, acmeAccountId: null);

        var tags = policy.ToCertificateTags(s_endpoint);

        using var metadata = JsonDocument.Parse(tags["AutoCert"]);
        Assert.False(metadata.RootElement.TryGetProperty("acmeAccountId", out _));
    }

    [Fact]
    public void ToCertificatePolicyItem_WithAcmeAccountIdMetadata_RestoresAcmeAccountId()
    {
        var tags = CreatePolicy(profile: null, acmeAccountId: "example-rsa-dv").ToCertificateTags(s_endpoint);
        var certificate = CreateCertificate(tags);

        var policy = certificate.ToCertificatePolicyItem("test-vault");

        Assert.Equal("example-rsa-dv", policy.AcmeAccountId);
    }

    [Fact]
    public void GetAcmeAccountId_WithAcmeAccountIdMetadata_ReturnsAcmeAccountId()
    {
        var tags = CreatePolicy(profile: null, acmeAccountId: "example-rsa-dv").ToCertificateTags(s_endpoint);
        var certificate = CreateCertificate(tags);

        Assert.Equal("example-rsa-dv", certificate.Properties.GetAcmeAccountId());
    }

    [Fact]
    public void GetAcmeAccountId_WithoutAcmeAccountIdMetadata_ReturnsNull()
    {
        var tags = CreatePolicy(profile: null).ToCertificateTags(s_endpoint);
        var certificate = CreateCertificate(tags);

        Assert.Null(certificate.Properties.GetAcmeAccountId());
    }

    private static CertificatePolicyItem CreatePolicy(string? profile, string? acmeAccountId = null)
    {
        return new CertificatePolicyItem
        {
            CertificateName = "example-com",
            DnsNames = ["example.com"],
            DnsProviderName = "Azure DNS",
            KeyType = "RSA",
            KeySize = 2048,
            Profile = profile,
            AcmeAccountId = acmeAccountId
        };
    }

    private static KeyVaultCertificateWithPolicy CreateCertificate(IDictionary<string, string> tags)
    {
        var subjectAlternativeNames = new SubjectAlternativeNames();
        subjectAlternativeNames.DnsNames.Add("example.com");

        var policy = new CertificatePolicy(WellKnownIssuerNames.Unknown, "CN=example.com", subjectAlternativeNames)
        {
            KeyType = CertificateKeyType.Rsa,
            KeySize = 2048
        };

        var properties = new CertificateProperties("example-com");

        foreach (var tag in tags)
        {
            properties.Tags[tag.Key] = tag.Value;
        }

        return CertificateModelFactory.KeyVaultCertificateWithPolicy(
            properties,
            new Uri("https://vault.example/keys/example-com/version"),
            new Uri("https://vault.example/secrets/example-com/version"),
            [],
            policy);
    }

    private static CertificateProperties CreateCertificateProperties(params (string Key, string Value)[] tags)
    {
        var properties = new CertificateProperties("example-com");

        foreach (var (key, value) in tags)
        {
            properties.Tags[key] = value;
        }

        return properties;
    }
}
