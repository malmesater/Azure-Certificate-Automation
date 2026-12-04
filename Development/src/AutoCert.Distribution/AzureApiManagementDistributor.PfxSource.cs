using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using Azure.ResourceManager.ApiManagement;
using Azure.ResourceManager.ApiManagement.Models;

namespace AutoCert.Distribution;

public sealed partial class AzureApiManagementDistributor
{
    /// <summary>
    /// Reads the certificate's raw PFX bytes from the bot's own Key Vault and embeds them
    /// directly into <paramref name="serviceData"/>'s hostname configuration for
    /// <paramref name="hostName"/> (adding or updating <paramref name="existingConfiguration"/>
    /// in place). A fresh random password is generated in memory purely to satisfy the PFX
    /// container format — it is never persisted or logged.
    /// </summary>
    /// <returns>
    /// A terminal <see cref="DistributionResult"/> (failure or up-to-date skip) if the caller
    /// should return immediately without issuing a PATCH; <see langword="null"/> if the service
    /// data was updated in place and the caller should proceed to submit it.
    /// </returns>
    private async Task<DistributionResult?> ApplyPfxCertificateAsync(
        DistributionContext context,
        DistributionTarget target,
        string hostName,
        HostnameType hostnameType,
        ApiManagementServiceData serviceData,
        HostnameConfiguration? existingConfiguration,
        bool defaultSslBinding,
        bool negotiateClientCertificate,
        List<DistributionStep> steps,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        // Already reflects the requested certificate — Azure populates Certificate.Thumbprint
        // from whatever was last successfully applied, so this check runs before any bytes are
        // read or re-embedded and avoids the infrastructure-lockout PATCH entirely when nothing
        // actually changed.
        if (existingConfiguration?.Certificate is { } currentCertificate
            && string.Equals(currentCertificate.Thumbprint, context.Thumbprint, StringComparison.OrdinalIgnoreCase))
        {
            return DistributionResult.Skip(target, startedAt, $"Hostname configuration '{hostName}' already matches the current certificate thumbprint '{context.Thumbprint}'.");
        }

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

            // Generated fresh per-upload and never persisted: it only unlocks the PFX at API
            // Management's import time, not afterward.
            var pfxPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var pfxWithPassword = certificateCollection.Export(X509ContentType.Pkcs12, pfxPassword)
                ?? throw new InvalidOperationException("Exporting the PFX certificate for upload returned no data.");

            if (existingConfiguration is null)
            {
                existingConfiguration = new HostnameConfiguration(hostnameType, hostName);
                serviceData.HostnameConfigurations.Add(existingConfiguration);
            }

            existingConfiguration.CertificateSource = CertificateSource.Custom;
            existingConfiguration.EncodedCertificate = Convert.ToBase64String(pfxWithPassword);
            existingConfiguration.CertificatePassword = pfxPassword;
            existingConfiguration.KeyVaultSecretUri = null;
            existingConfiguration.IdentityClientId = null;
            existingConfiguration.IsDefaultSslBindingEnabled = defaultSslBinding;
            existingConfiguration.IsClientCertificateNegotiationEnabled = negotiateClientCertificate;

            steps.Add(new DistributionStep(
                "upload-pfx",
                DistributionOutcome.Succeeded,
                $"Embedded the current PFX certificate directly into hostname configuration '{hostName}'."));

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
