using System.Buffers.Text;
using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

using AutoCert.Acme.Models;

namespace AutoCert.Acme;

public sealed partial class AcmeClient
{
    public async Task<AcmeCertificateChain> DownloadCertificateAsync(
        AcmeAccountHandle account,
        Uri certificateUrl,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(certificateUrl);

        var response = await SendPostAsGetAsync(
            account.Signer,
            account.AccountUrl,
            certificateUrl,
            cancellationToken,
            PemCertificateChainMediaType).ConfigureAwait(false);
        EnsurePemCertificateChainResponse(response);
        var pem = Encoding.ASCII.GetString(response.Body.Span);
        var certificates = ParsePemCertificateChain(pem);

        return new AcmeCertificateChain
        {
            PemChain = pem,
            Certificates = certificates,
            AlternateCertificateUrls = response.Links.Where(x => string.Equals(x.Relation, "alternate", StringComparison.OrdinalIgnoreCase)).Select(x => x.Uri).ToArray(),
            IssuerCertificateUrls = response.Links.Where(x => string.Equals(x.Relation, "up", StringComparison.OrdinalIgnoreCase)).Select(x => x.Uri).ToArray()
        };
    }

    public async Task RevokeCertificateAsync(
        AcmeAccountHandle account,
        ReadOnlyMemory<byte> certificateDer,
        int? reason = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);

        var directory = await EnsureDirectoryAsync(forceRefresh: false, cancellationToken).ConfigureAwait(false);

        if (directory.RevokeCertificate is null)
        {
            throw new InvalidOperationException("The ACME server does not advertise the revokeCert resource.");
        }

        var request = new AcmeRevocationRequest
        {
            Certificate = Base64Url.EncodeToString(certificateDer.Span),
            Reason = reason
        };

        _ = await SendSignedRequestAsync(
            directory.RevokeCertificate,
            account.Signer,
            account.AccountUrl,
            SerializeUtf8(request),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task RevokeCertificateAsync(
        AcmeSigner certificateSigner,
        ReadOnlyMemory<byte> certificateDer,
        int? reason = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(certificateSigner);

        var directory = await EnsureDirectoryAsync(forceRefresh: false, cancellationToken).ConfigureAwait(false);

        if (directory.RevokeCertificate is null)
        {
            throw new InvalidOperationException("The ACME server does not advertise the revokeCert resource.");
        }

        var request = new AcmeRevocationRequest
        {
            Certificate = Base64Url.EncodeToString(certificateDer.Span),
            Reason = reason
        };

        _ = await SendSignedRequestAsync(
            directory.RevokeCertificate,
            certificateSigner,
            keyId: null,
            SerializeUtf8(request),
            cancellationToken).ConfigureAwait(false);
    }

    private static void EnsurePemCertificateChainResponse(AcmeRawResponse response)
    {
        var contentType = response.ContentType?.MediaType;

        if (contentType is not null && !string.Equals(contentType, PemCertificateChainMediaType, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"The ACME server returned '{contentType}' instead of '{PemCertificateChainMediaType}' for the certificate chain.");
        }
    }

    private static IReadOnlyList<X509Certificate2> ParsePemCertificateChain(string pem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pem);

        var certificates = new List<X509Certificate2>();
        var remaining = pem.AsSpan();

        while (!remaining.IsEmpty)
        {
            if (!PemEncoding.TryFind(remaining, out var fields))
            {
                if (remaining.Trim().Length == 0)
                {
                    break;
                }

                throw new InvalidOperationException("The PEM response contains invalid data.");
            }

            var label = remaining[fields.Label].ToString();

            if (!string.Equals(label, "CERTIFICATE", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The PEM response contains data other than certificates.");
            }

            var decodedDataLength = fields.DecodedDataLength;
            var der = new byte[decodedDataLength];

            if (!Convert.TryFromBase64Chars(remaining[fields.Base64Data], der, out _))
            {
                throw new InvalidOperationException("The PEM response contains invalid base64 data.");
            }

            certificates.Add(X509CertificateLoader.LoadCertificate(der));
            remaining = remaining[fields.Location.End.Value..];
        }

        if (certificates.Count == 0)
        {
            throw new InvalidOperationException("The PEM response did not contain any certificates.");
        }

        return certificates;
    }

    private static byte[] GetAuthorityKeyIdentifier(X509Certificate2 certificate)
    {
        var extension = certificate.Extensions["2.5.29.35"]
            ?? throw new InvalidOperationException("The certificate does not contain an Authority Key Identifier extension.");

        var reader = new AsnReader(extension.RawData, AsnEncodingRules.DER);
        var sequence = reader.ReadSequence();
        byte[]? authorityKeyIdentifier = null;

        while (sequence.HasData)
        {
            if (sequence.PeekTag().HasSameClassAndValue(new Asn1Tag(TagClass.ContextSpecific, 0)))
            {
                authorityKeyIdentifier = sequence.ReadOctetString(new Asn1Tag(TagClass.ContextSpecific, 0));
                break;
            }

            _ = sequence.ReadEncodedValue();
        }

        reader.ThrowIfNotEmpty();

        return authorityKeyIdentifier is { Length: > 0 }
            ? authorityKeyIdentifier
            : throw new InvalidOperationException("The certificate Authority Key Identifier extension does not contain a keyIdentifier value.");
    }

    private static byte[] GetDerEncodedSerialNumber(ReadOnlyMemory<byte> certificateDer)
    {
        var reader = new AsnReader(certificateDer, AsnEncodingRules.DER);
        var certificate = reader.ReadSequence();
        var tbsCertificate = certificate.ReadSequence();

        if (tbsCertificate.HasData && tbsCertificate.PeekTag().HasSameClassAndValue(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true)))
        {
            var version = tbsCertificate.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true));
            _ = version.ReadInteger();
            version.ThrowIfNotEmpty();
        }

        var serialNumber = tbsCertificate.ReadIntegerBytes().ToArray();
        reader.ThrowIfNotEmpty();

        return serialNumber.Length > 0
            ? serialNumber
            : throw new InvalidOperationException("The certificate serial number is missing.");
    }
}
