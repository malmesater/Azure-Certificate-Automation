namespace AutoCert.App.Providers;

public interface IDnsProvider
{
    string Name { get; }
    TimeSpan PropagationDelay { get; }
    Task<IReadOnlyList<DnsZone>> ListZonesAsync(CancellationToken cancellationToken = default);
    Task CreateTxtRecordAsync(DnsZone zone, string relativeRecordName, string[] values, CancellationToken cancellationToken = default);
    Task DeleteTxtRecordAsync(DnsZone zone, string relativeRecordName, CancellationToken cancellationToken = default);

    /// <summary>Whether this provider implements <see cref="CreateCnameRecordAsync"/>. Used to
    /// automatically bind a certificate's DNS name as an App Service custom domain — providers
    /// that only support the TXT records needed for ACME DNS-01 challenges leave this false.</summary>
    bool SupportsCustomDomainProvisioning => false;

    /// <summary>Creates (or replaces) a CNAME record. Only providers with
    /// <see cref="SupportsCustomDomainProvisioning"/> <c>true</c> need to implement this.</summary>
    Task CreateCnameRecordAsync(DnsZone zone, string relativeRecordName, string targetHostName, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException($"{Name} does not support automatic CNAME record creation yet.");
}
