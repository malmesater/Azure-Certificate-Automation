using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using Azure.ResourceManager.Network.Models;

namespace AutoCert.Distribution;

public sealed partial class AzureApplicationGatewayDistributor
{
    /// <summary>
    /// Reads the certificate's raw PFX bytes from the bot's own Key Vault and embeds them
    /// directly into <paramref name="gatewayData"/>'s SSL certificate (adding or updating
    /// <paramref name="existingCertificate"/> in place). A fresh random password is generated in
    /// memory purely to satisfy the PFX container format — it is never persisted or logged.
    /// </summary>
    /// <returns>
    /// A terminal <see cref="DistributionResult"/> (failure or up-to-date skip) if the caller
    /// should return immediately without issuing a PUT; <see langword="null"/> if the gateway
    /// data was updated in place and the caller should proceed to PUT it.
    /// </returns>
    private async Task<DistributionResult?> ApplyPfxCertificateAsync(
        DistributionContext context,
        DistributionTarget target,
        string sslCertificateName,
        Azure.ResourceManager.Network.ApplicationGatewayData gatewayData,
        ApplicationGatewaySslCertificate? existingCertificate,
        List<DistributionStep> steps,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        byte[] pfxBytes;

        try
        {
            var secret = await secretClient.GetSecretAsync(context.CertificateName, context.CertificateVersion, cancellationToken).ConfigureAwait(false);
            pfxBytes = Convert.FromBase64String(secret.Value.Value);
        }
        catch (Exception ex)
        {
            LogPfxFetchFailed(logger, target.Id, context.CertificateName, ex.Message);
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Failed to read the PFX certificate '{context.CertificateName}' (version '{context.CertificateVersion}') from Key Vault: {ex.Message}");
        }

        X509Certificate2Collection certificateCollection;

        try
        {
            certificateCollection = X509CertificateLoader.LoadPkcs12Collection(pfxBytes, password: null, X509KeyStorageFlags.Exportable);
        }
        catch (Exception ex)
        {
            return DistributionResult.Failure(target, startedAt, $"Failed to parse the PFX certificate read from Key Vault: {ex.Message}");
        }

        try
        {
            var leafCertificate = certificateCollection.OfType<X509Certificate2>().FirstOrDefault(certificate => certificate.HasPrivateKey);

            if (leafCertificate is null)
            {
                return DistributionResult.Failure(target, startedAt, "The PFX certificate read from Key Vault does not contain a private key.");
            }

            if (existingCertificate?.PublicCertData is { } publicCertData
                && TryDecodePublicCertData(publicCertData) is { } existingPublicCertBytes
                && existingPublicCertBytes.AsSpan().SequenceEqual(leafCertificate.RawData))
            {
                return DistributionResult.Skip(target, startedAt, $"SSL certificate '{sslCertificateName}' already matches the current certificate — no PFX re-upload needed.");
            }

            // Generated fresh per-upload and never persisted: it only unlocks the PFX at
            // Application Gateway's import time, not afterward.
            var pfxPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var pfxWithPassword = certificateCollection.Export(X509ContentType.Pkcs12, pfxPassword)
                ?? throw new InvalidOperationException("Exporting the PFX certificate for upload returned no data.");

            if (existingCertificate is null)
            {
                existingCertificate = new ApplicationGatewaySslCertificate { Name = sslCertificateName };
                gatewayData.SslCertificates.Add(existingCertificate);
            }

            existingCertificate.Data = BinaryData.FromObjectAsJson(Convert.ToBase64String(pfxWithPassword));
            existingCertificate.Password = pfxPassword;
            existingCertificate.KeyVaultSecretId = null;

            steps.Add(new DistributionStep(
                "upload-pfx",
                DistributionOutcome.Succeeded,
                $"Embedded the current PFX certificate directly into SSL certificate '{sslCertificateName}'."));

            return null;
        }
        finally
        {
            foreach (var certificate in certificateCollection)
            {
                certificate.Dispose();
            }
        }
    }
}
