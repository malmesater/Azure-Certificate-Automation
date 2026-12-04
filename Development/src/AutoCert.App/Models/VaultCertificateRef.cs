namespace AutoCert.App.Models;

/// <summary>
/// Identifies one certificate within a specific Key Vault. Certificate names are only unique
/// *within* a vault (Key Vault's own constraint), not across every vault this bot manages, so
/// the renewal pipeline threads this pair everywhere it used to thread a bare certificate name.
/// </summary>
public sealed record VaultCertificateRef(string VaultName, string CertificateName);
