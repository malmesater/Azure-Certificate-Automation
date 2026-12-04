namespace AutoCert.Distribution;

/// <summary>
/// Creates the DNS records a distributor needs to add a hostname as a verified custom
/// domain on an Azure resource (App Service site, Front Door profile, ...), using
/// whichever DNS zone/provider the bot has access to. Defined here (not in the App
/// project, which owns the actual DNS provider implementations) because
/// <c>AutoCert.Distribution</c> cannot reference <c>AutoCert.App</c> — the
/// App project implements and registers this interface instead, mirroring how
/// <see cref="AzureDistributorOptions"/> already crosses the same boundary.
/// </summary>
/// <remarks>
/// Deliberately record-shape-agnostic: each distributor knows its own target's domain-
/// verification convention (App Service's <c>asuid.&lt;hostName&gt;</c> TXT record vs.
/// Front Door's <c>_dnsauth.&lt;hostName&gt;</c>, for example) and builds the
/// <see cref="DnsRecordSpec"/> list itself. This type only owns "is there a DNS zone I can
/// write to for this hostname" — not what any particular target needs written into it.
/// </remarks>
public interface IHostNameDnsProvisioner
{
    /// <summary>
    /// Creates every record in <paramref name="records"/>, all relative to the same DNS
    /// zone matching <paramref name="hostName"/>. Returns how long to wait before relying
    /// on them (e.g. before asking the target service to validate domain ownership), to
    /// give the records time to propagate.
    /// </summary>
    /// <exception cref="InvalidOperationException">No matching DNS zone is registered for <paramref name="hostName"/>.</exception>
    /// <exception cref="NotSupportedException"><paramref name="hostName"/> is a DNS zone apex/root domain, or no configured DNS provider supports automatic provisioning.</exception>
    Task<TimeSpan> ProvisionAsync(string hostName, IReadOnlyList<DnsRecordSpec> records, CancellationToken cancellationToken = default);

    /// <summary>
    /// Read-only check for whether <see cref="ProvisionAsync"/> would definitely fail for
    /// <paramref name="hostName"/> — no matching DNS zone, a zone apex/root domain, or no
    /// configured provider supports it — without attempting anything. Lets a caller decide
    /// whether to bother auto-triggering distribution at all, instead of registering a doomed
    /// attempt as a failed run.
    /// </summary>
    Task<bool> RequiresManualBindingAsync(string hostName, CancellationToken cancellationToken = default);
}

/// <summary>DNS record type <see cref="DnsRecordSpec"/> can describe.</summary>
public enum DnsRecordKind
{
    Cname,
    Txt
}

/// <summary>
/// One DNS record a distributor needs written into the zone matching a hostname it's
/// provisioning. <see cref="NamePrefix"/> is prepended to the hostname's zone-relative
/// record name — e.g. for hostname <c>app.example.com</c> in zone <c>example.com</c>
/// (relative name <c>app</c>), a prefix of <c>"asuid."</c> produces the record name
/// <c>asuid.app</c>, and an empty prefix produces the record name <c>app</c> itself.
/// </summary>
public sealed record DnsRecordSpec(string NamePrefix, DnsRecordKind Kind, string Value);
