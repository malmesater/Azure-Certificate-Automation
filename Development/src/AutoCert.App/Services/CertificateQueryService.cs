using AutoCert.App.Extensions;
using AutoCert.App.Infrastructure;
using AutoCert.App.Models;
using AutoCert.App.Options;

using Azure.Security.KeyVault.Certificates;

using Microsoft.Extensions.Options;

namespace AutoCert.App.Services;

public class CertificateQueryService(
    KeyVaultRegistry keyVaultRegistry,
    IOptions<AutoCertOptions> options)
{
    private readonly AutoCertOptions _options = options.Value;

    // Key Vault has no "list certificates with policy" API, so each certificate requires its own
    // GetCertificate round-trip. Fetch them in parallel with a bounded degree to avoid throttling.
    private const int MaxParallelism = 8;

    // Lists every vault this bot manages (home vault first) and fans a per-certificate lookup out
    // across all of them, tagging each result with the vault it came from — certificate names are
    // only unique within a single vault, not across every vault this bot manages.
    public async Task<IReadOnlyList<CertificateItem>> GetAllCertificatesAsync(CancellationToken cancellationToken = default)
    {
        var result = new List<CertificateItem>();

        foreach (var vault in keyVaultRegistry.GetAll())
        {
            result.AddRange(await GetCertificatesForVaultAsync(vault, cancellationToken));
        }

        return result;
    }

    private async Task<IReadOnlyList<CertificateItem>> GetCertificatesForVaultAsync(KeyVaultReference vault, CancellationToken cancellationToken)
    {
        var certificateClient = keyVaultRegistry.GetClients(vault.Name).Certificates;

        var properties = new List<CertificateProperties>();

        await foreach (var certificate in certificateClient.GetPropertiesOfCertificatesAsync(cancellationToken: cancellationToken))
        {
            properties.Add(certificate);
        }

        // Preserve enumeration order by writing each result into its own slot.
        var result = new CertificateItem[properties.Count];

        await Parallel.ForEachAsync(
            Enumerable.Range(0, properties.Count),
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallelism, CancellationToken = cancellationToken },
            async (index, token) =>
            {
                var certificate = properties[index];

                var certificateItem = (await certificateClient.GetCertificateAsync(certificate.Name, token)).Value.ToCertificateItem(vault.Name);

                certificateItem.IsIssuedByAutoCert = certificate.IsIssuedByAutoCert();
                certificateItem.IsSameEndpoint = certificate.IsSameEndpoint(_options.RequireEndpoint());

                result[index] = certificateItem;
            });

        return result;
    }

    // Renewal status only needs the tag-derived flags, which are all available from the certificate
    // list. This avoids the per-certificate GetCertificate round-trips that GetAllCertificatesAsync needs.
    public async Task<IReadOnlyList<CertificateRenewalTarget>> GetRenewalTargetsAsync(CancellationToken cancellationToken = default)
    {
        var result = new List<CertificateRenewalTarget>();

        foreach (var vault in keyVaultRegistry.GetAll())
        {
            var certificateClient = keyVaultRegistry.GetClients(vault.Name).Certificates;

            await foreach (var properties in certificateClient.GetPropertiesOfCertificatesAsync(cancellationToken: cancellationToken))
            {
                result.Add(new CertificateRenewalTarget(
                    vault.Name,
                    properties.Name,
                    properties.Enabled != false,
                    properties.IsIssuedByAutoCert(),
                    properties.IsSameEndpoint(_options.RequireEndpoint())));
            }
        }

        return result;
    }
}
