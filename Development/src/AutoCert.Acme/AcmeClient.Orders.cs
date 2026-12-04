using System.Buffers.Text;
using System.Security.Cryptography.X509Certificates;

using AutoCert.Acme.Models;

namespace AutoCert.Acme;

public sealed partial class AcmeClient
{
    public async Task<AcmeResult<AcmeOrderListResource>> GetOrdersAsync(
        AcmeAccountHandle account,
        Uri? ordersUrl = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);

        var targetUrl = ordersUrl ?? account.Account.Orders ?? throw new InvalidOperationException("The account resource does not include an orders URL.");
        var response = await SendPostAsGetAsync(account.Signer, account.AccountUrl, targetUrl, cancellationToken).ConfigureAwait(false);

        return CreateResult(response, DeserializeUtf8<AcmeOrderListResource>(response.Body));
    }

    public async Task<AcmeResult<AcmeOrderResource>> CreateOrderAsync(
        AcmeAccountHandle account,
        AcmeNewOrderRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(request);

        var directory = await EnsureDirectoryAsync(forceRefresh: false, cancellationToken).ConfigureAwait(false);
        var response = await SendSignedRequestAsync(
            directory.NewOrder,
            account.Signer,
            account.AccountUrl,
            SerializeUtf8(request),
            cancellationToken).ConfigureAwait(false);

        return CreateResult(response, DeserializeUtf8<AcmeOrderResource>(response.Body));
    }

    public Task<AcmeResult<AcmeOrderResource>> CreateOrderAsync(
        AcmeAccountHandle account,
        IReadOnlyList<AcmeIdentifier> identifiers,
        string? profile = null,
        string? replaces = null,
        DateTimeOffset? notBefore = null,
        DateTimeOffset? notAfter = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identifiers);

        return CreateOrderAsync(
            account,
            new AcmeNewOrderRequest
            {
                Identifiers = identifiers,
                NotBefore = notBefore,
                NotAfter = notAfter,
                Replaces = replaces,
                Profile = profile
            },
            cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, string>> GetAdvertisedProfilesAsync(CancellationToken cancellationToken = default)
    {
        var directory = await EnsureDirectoryAsync(forceRefresh: false, cancellationToken).ConfigureAwait(false);
        return AcmeProfileValidation.GetAdvertisedProfiles(directory);
    }

    public async Task<bool> IsProfileAdvertisedAsync(string profile, CancellationToken cancellationToken = default)
    {
        var directory = await EnsureDirectoryAsync(forceRefresh: false, cancellationToken).ConfigureAwait(false);
        return AcmeProfileValidation.IsProfileAdvertised(directory, profile);
    }

    public async Task EnsureProfileIsAdvertisedAsync(string profile, CancellationToken cancellationToken = default)
    {
        var directory = await EnsureDirectoryAsync(forceRefresh: false, cancellationToken).ConfigureAwait(false);
        AcmeProfileValidation.EnsureProfileIsAdvertised(directory, profile);
    }

    public async Task<AcmeResult<AcmeOrderResource>> GetOrderAsync(
        AcmeAccountHandle account,
        Uri orderUrl,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(orderUrl);

        var response = await SendPostAsGetAsync(account.Signer, account.AccountUrl, orderUrl, cancellationToken).ConfigureAwait(false);

        return CreateResult(response, DeserializeUtf8<AcmeOrderResource>(response.Body));
    }

    public async Task<AcmeResult<AcmeRenewalInfoResource>> GetRenewalInfoAsync(
        string certificateIdentifier,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(certificateIdentifier);

        var directory = await EnsureDirectoryAsync(forceRefresh: false, cancellationToken).ConfigureAwait(false);

        if (directory.RenewalInfo is null)
        {
            throw new InvalidOperationException("The ACME server does not advertise the renewalInfo resource.");
        }

        var requestUrl = CreateResourceUrl(directory.RenewalInfo, certificateIdentifier);
        var response = await SendBootstrapRequestAsync(HttpMethod.Get, requestUrl, cancellationToken, JsonMediaType).ConfigureAwait(false);
        var resource = DeserializeUtf8<AcmeRenewalInfoResource>(response.Body);

        if (resource.SuggestedWindow.End <= resource.SuggestedWindow.Start)
        {
            throw new InvalidOperationException("The ACME server returned an invalid renewalInfo suggestedWindow.");
        }

        return CreateResult(response, resource);
    }

    public Task<AcmeResult<AcmeRenewalInfoResource>> GetRenewalInfoAsync(
        X509Certificate2 certificate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(certificate);

        return GetRenewalInfoAsync(CreateCertificateIdentifier(certificate), cancellationToken);
    }

    public static string CreateCertificateIdentifier(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);

        var authorityKeyIdentifier = GetAuthorityKeyIdentifier(certificate);
        var serialNumber = GetDerEncodedSerialNumber(certificate.RawData);

        return CreateCertificateIdentifier(authorityKeyIdentifier, serialNumber);
    }

    public static string CreateCertificateIdentifier(ReadOnlySpan<byte> authorityKeyIdentifier, ReadOnlySpan<byte> serialNumber)
    {
        if (authorityKeyIdentifier.IsEmpty)
        {
            throw new ArgumentException("The Authority Key Identifier must not be empty.", nameof(authorityKeyIdentifier));
        }

        if (serialNumber.IsEmpty)
        {
            throw new ArgumentException("The DER-encoded certificate serial number must not be empty.", nameof(serialNumber));
        }

        return $"{Base64Url.EncodeToString(authorityKeyIdentifier)}.{Base64Url.EncodeToString(serialNumber)}";
    }

    public async Task<AcmeResult<AcmeOrderResource>> FinalizeOrderAsync(
        AcmeAccountHandle account,
        Uri finalizeUrl,
        ReadOnlyMemory<byte> certificateSigningRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(finalizeUrl);

        var request = new AcmeFinalizeOrderRequest
        {
            Csr = Base64Url.EncodeToString(certificateSigningRequest.Span)
        };

        var response = await SendSignedRequestAsync(
            finalizeUrl,
            account.Signer,
            account.AccountUrl,
            SerializeUtf8(request),
            cancellationToken).ConfigureAwait(false);

        return CreateResult(response, DeserializeUtf8<AcmeOrderResource>(response.Body));
    }
}
