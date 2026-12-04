using System.Net;
using System.Security.Cryptography.X509Certificates;

using AutoCert.Acme;
using AutoCert.Acme.Models;
using AutoCert.App.Acme;
using AutoCert.App.Extensions;
using AutoCert.App.Models;
using AutoCert.App.Options;

using Azure.Security.KeyVault.Certificates;

using Microsoft.Azure.Functions.Worker;
namespace AutoCert.App.Functions.Orchestration;

public partial class AcmeOrderActivities
{
    [Function(nameof(FinalizeOrder))]
    public async Task<OrderDetails> FinalizeOrder([ActivityTrigger] (CertificatePolicyItem, OrderDetails) input)
    {
        var (certificatePolicyItem, orderDetails) = input;
        var certificateClient = keyVaultRegistry.GetClients(certificatePolicyItem.VaultName ?? keyVaultRegistry.Home.Name).Certificates;

        byte[] csr;

        try
        {
            var certificatePolicy = certificatePolicyItem.ToCertificatePolicy();
            var tags = certificatePolicyItem.ToCertificateTags(_options.RequireEndpoint());

            var certificateOperation = await certificateClient.StartCreateCertificateAsync(
                certificatePolicyItem.CertificateName,
                certificatePolicy,
                tags: tags,
                preserveCertificateOrder: true);

            csr = certificateOperation.Properties.Csr;
        }
        catch (Azure.RequestFailedException ex) when (ex.Status == (int)HttpStatusCode.Conflict)
        {
            var certificateOperation = await certificateClient.GetCertificateOperationAsync(certificatePolicyItem.CertificateName);

            csr = certificateOperation.Properties.Csr;
        }

        try
        {
            var acmeContext = await acmeClientFactory.CreateClientAsync(certificatePolicyItem.AcmeAccountId);

            return OrderDetails.FromResult(
                await acmeContext.Client.FinalizeOrderAsync(
                    acmeContext.Account,
                    orderDetails.Payload.Finalize ?? throw new InvalidOperationException("The ACME order did not include a finalize URL."),
                    csr),
                orderDetails.OrderUrl);
        }
        catch (AcmeProtocolException ex)
        {
            throw ex.ToActivityException();
        }
    }

    [Function(nameof(CheckIsValid))]
    public async Task<OrderDetails> CheckIsValid([ActivityTrigger] (OrderDetails, string?) input)
    {
        var (orderDetails, accountId) = input;

        try
        {
            var acmeContext = await acmeClientFactory.CreateClientAsync(accountId);

            orderDetails = OrderDetails.FromResult(await acmeContext.Client.GetOrderAsync(acmeContext.Account, orderDetails.OrderUrl), orderDetails.OrderUrl);
        }
        catch (AcmeProtocolException ex)
        {
            throw ex.ToActivityException();
        }

        if (orderDetails.Payload.Status == AcmeOrderStatuses.Invalid)
        {
            throw new InvalidOperationException("The ACME order became invalid during finalization. Review the reported problem and retry the operation.");
        }

        if (orderDetails.Payload.Status != AcmeOrderStatuses.Valid)
        {
            throw new RetriableActivityException($"ACME order finalization is still in progress. Current order status: {orderDetails.Payload.Status}. The operation will be retried automatically.");
        }

        return orderDetails;
    }

    [Function(nameof(MergeCertificate))]
    public async Task<CertificateItem> MergeCertificate([ActivityTrigger] (string, string, OrderDetails, string?) input)
    {
        var (certificateName, vaultName, orderDetails, accountId) = input;
        var certificateClient = keyVaultRegistry.GetClients(vaultName).Certificates;

        X509Certificate2Collection x509Certificates;

        try
        {
            var acmeContext = await acmeClientFactory.CreateClientAsync(accountId);

            x509Certificates = await acmeContext.Client.GetOrderCertificateAsync(acmeContext.Account, orderDetails, _options.PreferredChain);
        }
        catch (AcmeProtocolException ex)
        {
            throw ex.ToActivityException();
        }

        var mergeCertificateOptions = new MergeCertificateOptions(
            certificateName,
            // Submitted exactly as the ACME server returned it (leaf, then its issuer(s) —
            // RFC 8555 §7.4.2) — do NOT reverse this. StartCreateCertificateAsync above is called
            // with preserveCertificateOrder: true, which per the SDK's own doc comment ("preserves
            // its ORIGINAL order... the default value is false, which sets the leaf certificate at
            // index 0") means Key Vault stores/exports whatever order is submitted here VERBATIM,
            // with no leaf auto-detection. A previous version of this code reversed the chain
            // (issuer-first) based on a mistaken belief that Key Vault itself reverses the merged
            // chain on export — it doesn't, with preserveCertificateOrder true. That combination
            // silently merged successfully (Key Vault performs no order validation here) but stored
            // an intermediate/root certificate at index 0 instead of the leaf, which is exactly what
            // every downstream consumer of "the certificate" (Key Vault VM extensions' InitFromPEM,
            // openssl, etc.) reads first — producing "Mismatched X509 and private key" the moment
            // anything actually tried to pair it with the real (leaf) private key, even though the
            // merge call itself reported success. Confirmed live via Application Insights: a single,
            // non-racing issuance still produced a mismatched secret purely from this ordering bug.
            x509Certificates
                .Cast<X509Certificate2>()
                .Select(static certificate => certificate.RawData)
                .ToArray()
        );

        var mergedCertificate = (await certificateClient.MergeCertificateAsync(mergeCertificateOptions)).Value;

        // ARI による更新判定に使う ACME Certificate Identifier (AKI + Serial) をタグに保存する
        var certificateIdentifier = AcmeClient.CreateCertificateIdentifier(x509Certificates[0]);

        mergedCertificate.Properties.Tags.SetCertificateId(certificateIdentifier);

        await certificateClient.UpdateCertificatePropertiesAsync(mergedCertificate.Properties);

        return mergedCertificate.ToCertificateItem(vaultName);
    }
}
