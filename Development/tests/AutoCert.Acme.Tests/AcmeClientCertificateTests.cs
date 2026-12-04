using System.Net;


using Xunit;

namespace AutoCert.Acme.Tests;

public sealed class AcmeClientCertificateTests
{
    [Fact]
    public async Task GetRenewalInfoAsync_ThrowsForInvalidSuggestedWindow()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        var renewalInfoUrl = new Uri("https://example.com/acme/renewal-info");
        const string certificateIdentifier = "AQID.f4CB";
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(httpClient, directoryUrl);

        AcmeTestSupport.EnqueueDirectory(handler, renewalInfo: renewalInfoUrl);
        handler.Enqueue(_ => AcmeTestSupport.CreateJsonResponse(HttpStatusCode.OK, new
        {
            suggestedWindow = new
            {
                start = DateTimeOffset.UtcNow,
                end = DateTimeOffset.UtcNow.AddMinutes(-5)
            }
        }));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetRenewalInfoAsync(certificateIdentifier, TestContext.Current.CancellationToken));

        var renewalRequest = Assert.Single(handler.Requests, x => x.RequestUri == new Uri($"{renewalInfoUrl}/{certificateIdentifier}"));
        Assert.Equal(["application/json"], renewalRequest.AcceptMediaTypes);
        Assert.Equal("The ACME server returned an invalid renewalInfo suggestedWindow.", exception.Message);
    }

    [Fact]
    public async Task DownloadCertificateAsync_RequestsPemChainAndParsesCertificate()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        var newNonceUrl = new Uri("https://example.com/acme/new-nonce");
        var certificateUrl = new Uri("https://example.com/acme/certificate/1");
        var alternateCertificateUrl = new Uri("https://example.com/acme/certificate/alternate");
        var issuerCertificateUrl = new Uri("https://example.com/acme/issuer/1");
        using var signer = AcmeSigner.CreateP256();
        using var certificate = AcmeTestSupport.CreateCertificate();
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(httpClient, directoryUrl);

        AcmeTestSupport.EnqueueDirectory(handler, newNonce: newNonceUrl);
        AcmeTestSupport.EnqueueNonce(handler);
        handler.Enqueue(_ =>
        {
            var response = AcmeTestSupport.CreateResponse(
                HttpStatusCode.OK,
                certificate.ExportCertificatePem(),
                AcmeTestSupport.PemCertificateChainMediaType,
                replayNonce: "bm9uY2Uy");
            response.Headers.TryAddWithoutValidation("Link", $"<{alternateCertificateUrl}>;rel=\"alternate\"");
            response.Headers.TryAddWithoutValidation("Link", $"<{issuerCertificateUrl}>;rel=\"up\"");
            return response;
        });

        var result = await client.DownloadCertificateAsync(AcmeTestSupport.CreateAccountHandle(signer), certificateUrl, TestContext.Current.CancellationToken);

        var certificateRequest = Assert.Single(handler.Requests, x => x.Method == HttpMethod.Post);
        Assert.Equal(certificateUrl, certificateRequest.RequestUri);
        Assert.Equal([AcmeTestSupport.PemCertificateChainMediaType], certificateRequest.AcceptMediaTypes);
        Assert.Equal("application/jose+json", certificateRequest.ContentType);
        Assert.Equal(certificate.Thumbprint, Assert.Single(result.Certificates).Thumbprint);
        Assert.Equal(certificate.ExportCertificatePem(), result.PemChain);
        Assert.Equal([alternateCertificateUrl], result.AlternateCertificateUrls);
        Assert.Equal([issuerCertificateUrl], result.IssuerCertificateUrls);
    }

    [Fact]
    public async Task DownloadCertificateAsync_ThrowsWhenServerReturnsNonPemContentType()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        var newNonceUrl = new Uri("https://example.com/acme/new-nonce");
        var certificateUrl = new Uri("https://example.com/acme/certificate/1");
        using var signer = AcmeSigner.CreateP256();
        using var certificate = AcmeTestSupport.CreateCertificate();
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(httpClient, directoryUrl);

        AcmeTestSupport.EnqueueDirectory(handler, newNonce: newNonceUrl);
        AcmeTestSupport.EnqueueNonce(handler);
        handler.Enqueue(_ => AcmeTestSupport.CreateResponse(HttpStatusCode.OK, certificate.ExportCertificatePem(), "application/pkix-cert", replayNonce: "bm9uY2Uy"));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.DownloadCertificateAsync(AcmeTestSupport.CreateAccountHandle(signer), certificateUrl, TestContext.Current.CancellationToken));

        Assert.Equal(
            $"The ACME server returned 'application/pkix-cert' instead of '{AcmeTestSupport.PemCertificateChainMediaType}' for the certificate chain.",
            exception.Message);
    }

    [Fact]
    public void CreateCertificateIdentifier_ReturnsBase64UrlEncodedSegments()
    {
        ReadOnlySpan<byte> authorityKeyIdentifier = [0x01, 0x02, 0x03];
        ReadOnlySpan<byte> serialNumber = [0x7f, 0x80, 0x81];

        var identifier = AcmeClient.CreateCertificateIdentifier(authorityKeyIdentifier, serialNumber);

        Assert.Equal("AQID.f4CB", identifier);
    }
}
