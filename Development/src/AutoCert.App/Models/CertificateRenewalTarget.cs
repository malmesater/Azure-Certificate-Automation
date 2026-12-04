namespace AutoCert.App.Models;

public sealed record CertificateRenewalTarget(string VaultName, string Name, bool Enabled, bool IsIssuedByAutoCert, bool IsSameEndpoint)
{
    public bool IsRenewable => Enabled && IsIssuedByAutoCert && IsSameEndpoint;
}
