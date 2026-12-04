using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using Azure;
using Azure.Core;
using Azure.ResourceManager.AppContainers;
using Azure.ResourceManager.AppContainers.Models;

namespace AutoCert.Distribution;

public sealed partial class AzureContainerAppsDistributor
{
    /// <summary>Whether a custom domain already binds SNI SSL to the given certificate resource.</summary>
    private static bool IsUpToDate(ContainerAppCustomDomain domain, ResourceIdentifier certificateResourceId)
        => domain.BindingType == ContainerAppCustomDomainBindingType.SniEnabled
           && domain.CertificateId == certificateResourceId;

    /// <summary>
    /// Ensures the Managed Environment certificate resource links to the certificate's current
    /// (versionless) Key Vault secret URI and identity — a no-op ARM-wise if it already does.
    /// </summary>
    /// <returns>Whether the certificate resource was actually created/updated, and a terminal failure result if the caller should abort immediately.</returns>
    private async Task<(bool Modified, DistributionResult? Failure)> ApplyKeyVaultReferenceCertificateAsync(
        ContainerAppManagedEnvironmentResource environment,
        AzureLocation location,
        DistributionContext context,
        DistributionTarget target,
        string certificateResourceName,
        string identity,
        List<DistributionStep> steps,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        if (context.KeyVaultUri is null)
        {
            return (false, DistributionResult.Failure(
                target,
                startedAt,
                "The Key Vault URI could not be determined from the distribution context — cannot build the Key Vault secret reference for Container Apps.",
                steps));
        }

        // Versionless secret URI: lets the Managed Environment poll Key Vault for new versions on
        // its own instead of pinning to the version active at distribution time.
        var expectedSecretUri = new Uri(context.KeyVaultUri, $"/secrets/{context.CertificateName}");

        var existing = await environment.GetContainerAppManagedEnvironmentCertificates()
            .GetIfExistsAsync(certificateResourceName, cancellationToken).ConfigureAwait(false);

        var upToDate = existing.HasValue
                       && existing.Value!.Data.Properties?.CertificateKeyVaultProperties is { } existingKeyVaultProperties
                       && existingKeyVaultProperties.KeyVaultUri == expectedSecretUri
                       && string.Equals(existingKeyVaultProperties.Identity, identity, StringComparison.OrdinalIgnoreCase);

        if (upToDate)
        {
            return (false, null);
        }

        var certificateData = new ContainerAppCertificateData(location)
        {
            Properties = new ContainerAppCertificateProperties
            {
                CertificateKeyVaultProperties = new ContainerAppCertificateKeyVaultProperties
                {
                    Identity = identity,
                    KeyVaultUri = expectedSecretUri
                }
            }
        };

        await environment.GetContainerAppManagedEnvironmentCertificates()
            .CreateOrUpdateAsync(WaitUntil.Completed, certificateResourceName, certificateData, cancellationToken)
            .ConfigureAwait(false);

        steps.Add(new DistributionStep(
            "link-keyvault-certificate",
            DistributionOutcome.Succeeded,
            $"{(existing.HasValue ? "Updated" : "Added")} Managed Environment certificate '{certificateResourceName}' to reference Key Vault secret '{expectedSecretUri}'."));

        return (true, null);
    }

    /// <summary>
    /// Reads the certificate's raw PFX bytes from the bot's own Key Vault and embeds them
    /// directly into the Managed Environment certificate resource. A fresh random password is
    /// generated in memory purely to satisfy the PFX container format — it is never persisted or
    /// logged.
    /// </summary>
    /// <returns>Whether the certificate resource was actually created/updated, and a terminal failure result if the caller should abort immediately.</returns>
    private async Task<(bool Modified, DistributionResult? Failure)> ApplyPfxCertificateAsync(
        ContainerAppManagedEnvironmentResource environment,
        AzureLocation location,
        DistributionContext context,
        DistributionTarget target,
        string certificateResourceName,
        List<DistributionStep> steps,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        var existing = await environment.GetContainerAppManagedEnvironmentCertificates()
            .GetIfExistsAsync(certificateResourceName, cancellationToken).ConfigureAwait(false);

        // Already reflects the requested certificate — avoids a needless Key Vault read and
        // re-upload when nothing actually changed.
        if (existing.HasValue
            && string.Equals(existing.Value!.Data.Properties?.Thumbprint, context.Thumbprint, StringComparison.OrdinalIgnoreCase))
        {
            return (false, null);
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
            return (false, DistributionResult.Failure(
                target,
                startedAt,
                $"Failed to read the PFX certificate '{context.CertificateName}' (version '{context.CertificateVersion}') from Key Vault: {ex.Message}",
                steps));
        }

        X509Certificate2Collection certificateCollection;

        try
        {
            certificateCollection = X509CertificateLoader.LoadPkcs12Collection(pfxBytes, password: null, X509KeyStorageFlags.Exportable);
        }
        catch (Exception ex)
        {
            return (false, DistributionResult.Failure(target, startedAt, $"Failed to parse the PFX certificate read from Key Vault: {ex.Message}", steps));
        }

        try
        {
            var leafCertificate = certificateCollection.OfType<X509Certificate2>().FirstOrDefault(certificate => certificate.HasPrivateKey);

            if (leafCertificate is null)
            {
                return (false, DistributionResult.Failure(target, startedAt, "The PFX certificate read from Key Vault does not contain a private key.", steps));
            }

            // Generated fresh per-upload and never persisted: it only unlocks the PFX at
            // Container Apps' import time, not afterward.
            var pfxPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var pfxWithPassword = certificateCollection.Export(X509ContentType.Pkcs12, pfxPassword)
                ?? throw new InvalidOperationException("Exporting the PFX certificate for upload returned no data.");

            var certificateData = new ContainerAppCertificateData(location)
            {
                Properties = new ContainerAppCertificateProperties
                {
                    Value = pfxWithPassword,
                    Password = pfxPassword
                }
            };

            await environment.GetContainerAppManagedEnvironmentCertificates()
                .CreateOrUpdateAsync(WaitUntil.Completed, certificateResourceName, certificateData, cancellationToken)
                .ConfigureAwait(false);

            steps.Add(new DistributionStep(
                "upload-pfx-certificate",
                DistributionOutcome.Succeeded,
                $"{(existing.HasValue ? "Updated" : "Added")} Managed Environment certificate '{certificateResourceName}' with the current PFX certificate."));

            return (true, null);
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
