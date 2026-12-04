namespace AutoCert.Distribution;

/// <summary>
/// Immutable runtime context describing the certificate that was just issued or renewed.
/// Passed to every <see cref="ICertificateDistributor"/> invocation for a given orchestration.
/// </summary>
public sealed class DistributionContext
{
    /// <summary>Key Vault certificate name.</summary>
    public required string CertificateName { get; init; }

    /// <summary>Name of the Key Vault this certificate was read from.</summary>
    public required string VaultName { get; init; }

    /// <summary>Key Vault URI. Combined with <see cref="CertificateName"/> yields the certificate identity.</summary>
    public required Uri KeyVaultUri { get; init; }

    /// <summary>
    /// Full ARM resource ID of the Key Vault holding the certificate (e.g.
    /// <c>/subscriptions/.../resourceGroups/.../providers/Microsoft.KeyVault/vaults/...</c>).
    /// Needed by distributors that reference the certificate by ARM resource ID rather than
    /// URI (e.g. <c>Microsoft.Web/certificates</c>' KeyVaultId when importing into App Service).
    /// Optional — null on environments deployed before this existed; distributors that need it
    /// must fail clearly rather than assume it's set.
    /// </summary>
    public string? KeyVaultResourceId { get; init; }

    /// <summary>Full versioned Key Vault certificate identifier (<c>https://kv.vault.azure.net/certificates/{name}/{version}</c>).</summary>
    public required Uri KeyVaultCertificateId { get; init; }

    /// <summary>Full versioned Key Vault secret identifier (PFX form) for callers that need the raw PFX bytes.</summary>
    public required Uri KeyVaultSecretId { get; init; }

    /// <summary>Certificate version. Matches the last segment of both identifiers above.</summary>
    public required string CertificateVersion { get; init; }

    /// <summary>Thumbprint of the newly renewed certificate (uppercase hex, no separators).</summary>
    public required string Thumbprint { get; init; }

    /// <summary>Thumbprint of the previous version, when a prior version existed. Distributors use this to remove the old binding after switching.</summary>
    public string? PreviousThumbprint { get; init; }

    /// <summary>UTC not-before time of the new certificate.</summary>
    public required DateTimeOffset NotBeforeUtc { get; init; }

    /// <summary>UTC not-after time of the new certificate.</summary>
    public required DateTimeOffset NotAfterUtc { get; init; }

    /// <summary>DNS names asserted by the certificate (SubjectAltName / commonName).</summary>
    public IReadOnlyList<string> DnsNames { get; init; } = [];

    /// <summary>Correlation identifier propagated end-to-end for tracing (typically the Durable orchestration instance id).</summary>
    public required string CorrelationId { get; init; }
}
