using System.Security.Cryptography.X509Certificates;

namespace AutoCert.App.Infrastructure;

/// <summary>
/// Reads the DNS names a certificate is valid for, and matches them against a host the same way a
/// TLS client would. Used to catch a wrong certificate-to-target mapping locally, before handing
/// the certificate to a service that would reject it with a far less specific error.
/// </summary>
internal static class CertificateSubjectNames
{
    /// <summary>
    /// Distinct DNS names a certificate is valid for — every Subject Alternative Name entry, plus
    /// the subject CN as a fallback for certificates issued without a SAN extension (rare, but
    /// some legacy/internal CAs still do this).
    /// </summary>
    public static IReadOnlyList<string> GetDnsNames(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);

        var names = new List<string>();

        var sanExtension = certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().FirstOrDefault();
        if (sanExtension is not null)
        {
            names.AddRange(sanExtension.EnumerateDnsNames());
        }

        var subjectCn = certificate.GetNameInfo(X509NameType.DnsName, forIssuer: false);
        if (!string.IsNullOrWhiteSpace(subjectCn) && !names.Contains(subjectCn, StringComparer.OrdinalIgnoreCase))
        {
            names.Add(subjectCn);
        }

        return names;
    }

    /// <summary>
    /// Whether a certificate DNS name (exact or a leftmost <c>*.</c> wildcard) covers
    /// <paramref name="host"/>, using the same rule TLS clients use: a wildcard matches exactly one
    /// label and never the bare parent domain (<c>*.example.com</c> covers <c>sub.example.com</c>
    /// but not <c>example.com</c> or <c>a.sub.example.com</c>).
    /// </summary>
    public static bool Matches(string certificateDnsName, string host)
    {
        if (string.Equals(certificateDnsName, host, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!certificateDnsName.StartsWith("*.", StringComparison.Ordinal))
        {
            return false;
        }

        var suffix = certificateDnsName[1..]; // ".example.com"
        return host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) &&
               !host[..^suffix.Length].Contains('.');
    }

    /// <summary>
    /// Whether any of <paramref name="certificate"/>'s DNS names covers <paramref name="host"/>.
    /// </summary>
    public static bool CoversHost(X509Certificate2 certificate, string host) =>
        GetDnsNames(certificate).Any(dnsName => Matches(dnsName, host));
}
