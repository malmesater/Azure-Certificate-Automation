using AutoCert.App.Acme;
using AutoCert.App.Extensions;
using AutoCert.App.Infrastructure;
using AutoCert.App.Models;

using Azure.Security.KeyVault.Certificates;

namespace AutoCert.App.Services;

public class CertificateOperationService(
    AcmeClientFactory acmeClientFactory,
    KeyVaultRegistry keyVaultRegistry)
{
    // Called for both a fresh vault selection (RenewCertificate/the renewal scheduler) and to build
    // the CertificatePolicyItem the issuance orchestration ultimately writes back into — it always
    // sets CertificatePolicyItem.VaultName to the vault the certificate was actually read from.
    public async Task<CertificatePolicyItem> GetCertificatePolicyAsync(string vaultName, string certificateName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vaultName);
        ArgumentException.ThrowIfNullOrWhiteSpace(certificateName);

        var certificateClient = keyVaultRegistry.GetClients(vaultName).Certificates;

        KeyVaultCertificateWithPolicy certificate = await certificateClient.GetCertificateAsync(certificateName, cancellationToken);

        return certificate.ToCertificatePolicyItem(vaultName);
    }

    // Manual settings/revocation always operate on the home vault for now — the UI/API don't yet
    // expose a vault selector (see roadmap Phase 43 Part C/D), so a certificate living in a managed
    // vault can only be updated/revoked once that lands.
    public async Task<CertificateItem> UpdateCertificateSettingsAsync(string certificateName, CertificateSettingsUpdateItem update, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(certificateName);
        ArgumentNullException.ThrowIfNull(update);

        var certificateClient = keyVaultRegistry.GetHomeClients().Certificates;

        KeyVaultCertificateWithPolicy certificate = await certificateClient.GetCertificateAsync(certificateName, cancellationToken);

        certificate.Properties.Tags.UpdateCertificateMetadata(update.DnsProviderName, update.RotationEnabled, update.AcmeAccountId);

        await certificateClient.UpdateCertificatePropertiesAsync(certificate.Properties, cancellationToken);

        KeyVaultCertificateWithPolicy refreshed = await certificateClient.GetCertificateAsync(certificateName, cancellationToken);

        return refreshed.ToCertificateItem(keyVaultRegistry.Home.Name);
    }

    public async Task RevokeCertificateAsync(string certificateName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(certificateName);

        var certificateClient = keyVaultRegistry.GetHomeClients().Certificates;

        var response = await certificateClient.GetCertificateAsync(certificateName, cancellationToken);

        var acmeContext = await acmeClientFactory.CreateClientAsync(response.Value.Properties.GetAcmeAccountId());

        await acmeContext.Client.RevokeCertificateAsync(acmeContext.Account, response.Value.Cer, cancellationToken: cancellationToken);

        response.Value.Properties.Enabled = false;

        await certificateClient.UpdateCertificatePropertiesAsync(response.Value.Properties, cancellationToken);
    }
}
