using System.Buffers.Text;
using System.Net;
using System.Text.Json;

using AutoCert.Acme.Models;

using Xunit;

namespace AutoCert.Acme.Tests;

public sealed class AcmeClientOrderTests
{
    [Fact]
    public async Task CreateOrderAsync_ConvenienceOverload_SerializesIdentifiersAndOptionalFields()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        var orderUrl = new Uri("https://example.com/acme/order/1");
        using var signer = AcmeSigner.CreateP256();
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(httpClient, directoryUrl);
        var account = AcmeTestSupport.CreateAccountHandle(signer);
        var notBefore = DateTimeOffset.Parse("2025-01-01T00:00:00+00:00");
        var notAfter = DateTimeOffset.Parse("2025-02-01T00:00:00+00:00");

        AcmeTestSupport.EnqueueDirectory(handler);
        AcmeTestSupport.EnqueueNonce(handler);
        handler.Enqueue(_ => AcmeTestSupport.CreateJsonResponse(
            HttpStatusCode.Created,
            new
            {
                status = "pending",
                authorizations = new[] { "https://example.com/acme/authz/1" },
                finalize = "https://example.com/acme/finalize/1"
            },
            replayNonce: "bm9uY2Uy",
            location: orderUrl));

        var result = await client.CreateOrderAsync(
            account,
            [new AcmeIdentifier { Type = AcmeIdentifierTypes.Dns, Value = "example.com" }],
            profile: "tlsserver",
            replaces: "old-cert",
            notBefore: notBefore,
            notAfter: notAfter,
            cancellationToken: TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests, x => x.Method == HttpMethod.Post);
        using var payload = request.GetPayloadJson();
        Assert.Equal("example.com", payload.RootElement.GetProperty("identifiers")[0].GetProperty("value").GetString());
        Assert.Equal("tlsserver", payload.RootElement.GetProperty("profile").GetString());
        Assert.Equal("old-cert", payload.RootElement.GetProperty("replaces").GetString());
        Assert.Equal(notBefore, payload.RootElement.GetProperty("notBefore").GetDateTimeOffset());
        Assert.Equal(notAfter, payload.RootElement.GetProperty("notAfter").GetDateTimeOffset());
        Assert.Equal(orderUrl, result.Location);
        Assert.Equal(AcmeOrderStatuses.Pending, result.Resource.Status);
    }

    [Fact]
    public async Task FinalizeOrderAsync_EncodesCsrInPayload()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        var finalizeUrl = new Uri("https://example.com/acme/finalize/1");
        var csr = "csr-data"u8.ToArray();
        using var signer = AcmeSigner.CreateP256();
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(httpClient, directoryUrl);
        var account = AcmeTestSupport.CreateAccountHandle(signer);

        AcmeTestSupport.EnqueueDirectory(handler);
        AcmeTestSupport.EnqueueNonce(handler);
        handler.Enqueue(_ => AcmeTestSupport.CreateJsonResponse(HttpStatusCode.OK, new { status = "processing" }, replayNonce: "bm9uY2Uy"));

        var result = await client.FinalizeOrderAsync(account, finalizeUrl, csr, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests, x => x.Method == HttpMethod.Post);
        using var payload = request.GetPayloadJson();
        Assert.Equal(Base64Url.EncodeToString(csr), payload.RootElement.GetProperty("csr").GetString());
        Assert.Equal(AcmeOrderStatuses.Processing, result.Resource.Status);
    }

    [Fact]
    public async Task AnswerChallengeAsync_SendsEmptyObjectPayload()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        var challengeUrl = new Uri("https://example.com/acme/challenge/1");
        using var signer = AcmeSigner.CreateP256();
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(httpClient, directoryUrl);
        var account = AcmeTestSupport.CreateAccountHandle(signer);

        AcmeTestSupport.EnqueueDirectory(handler);
        AcmeTestSupport.EnqueueNonce(handler);
        handler.Enqueue(_ => AcmeTestSupport.CreateJsonResponse(HttpStatusCode.OK, new { type = "http-01", url = challengeUrl, status = "pending" }, replayNonce: "bm9uY2Uy"));

        var result = await client.AnswerChallengeAsync(account, challengeUrl, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests, x => x.Method == HttpMethod.Post);
        using var payload = request.GetPayloadJson();
        Assert.Equal(JsonValueKind.Object, payload.RootElement.ValueKind);
        Assert.False(payload.RootElement.EnumerateObject().Any());
        Assert.Equal(AcmeChallengeStatuses.Pending, result.Resource.Status);
    }

    [Fact]
    public async Task RevokeCertificateAsync_WithAccountHandle_UsesAccountKid()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        var revokeUrl = new Uri("https://example.com/acme/revoke-cert");
        var certificateDer = new byte[] { 1, 2, 3, 4 };
        using var signer = AcmeSigner.CreateP256();
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(httpClient, directoryUrl);
        var account = AcmeTestSupport.CreateAccountHandle(signer);

        handler.Enqueue(_ => AcmeTestSupport.CreateJsonResponse(HttpStatusCode.OK, new
        {
            newNonce = new Uri("https://example.com/acme/new-nonce"),
            newAccount = new Uri("https://example.com/acme/new-account"),
            newOrder = new Uri("https://example.com/acme/new-order"),
            revokeCert = revokeUrl
        }));
        handler.Enqueue(_ => AcmeTestSupport.CreateResponse(HttpStatusCode.OK, string.Empty, contentType: null, replayNonce: "bm9uY2Ux"));
        handler.Enqueue(_ => AcmeTestSupport.CreateResponse(HttpStatusCode.OK, string.Empty, contentType: "application/json", replayNonce: "bm9uY2Uy"));

        await client.RevokeCertificateAsync(account, certificateDer, reason: 1, cancellationToken: TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests, x => x.Method == HttpMethod.Post);
        using var payload = request.GetPayloadJson();
        using var protectedHeader = request.GetProtectedHeaderJson();
        Assert.Equal(Base64Url.EncodeToString(certificateDer), payload.RootElement.GetProperty("certificate").GetString());
        Assert.Equal(1, payload.RootElement.GetProperty("reason").GetInt32());
        Assert.Equal(account.AccountUrl.OriginalString, protectedHeader.RootElement.GetProperty("kid").GetString());
    }

    [Fact]
    public async Task RevokeCertificateAsync_WithCertificateSigner_UsesJwkHeader()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        var revokeUrl = new Uri("https://example.com/acme/revoke-cert");
        var certificateDer = new byte[] { 5, 6, 7, 8 };
        using var certificateSigner = AcmeSigner.CreateP256();
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(httpClient, directoryUrl);

        handler.Enqueue(_ => AcmeTestSupport.CreateJsonResponse(HttpStatusCode.OK, new
        {
            newNonce = new Uri("https://example.com/acme/new-nonce"),
            newAccount = new Uri("https://example.com/acme/new-account"),
            newOrder = new Uri("https://example.com/acme/new-order"),
            revokeCert = revokeUrl
        }));
        handler.Enqueue(_ => AcmeTestSupport.CreateResponse(HttpStatusCode.OK, string.Empty, contentType: null, replayNonce: "bm9uY2Ux"));
        handler.Enqueue(_ => AcmeTestSupport.CreateResponse(HttpStatusCode.OK, string.Empty, contentType: "application/json", replayNonce: "bm9uY2Uy"));

        await client.RevokeCertificateAsync(certificateSigner, certificateDer, reason: 0, cancellationToken: TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests, x => x.Method == HttpMethod.Post);
        using var protectedHeader = request.GetProtectedHeaderJson();
        Assert.True(protectedHeader.RootElement.TryGetProperty("jwk", out _));
        Assert.True(
            !protectedHeader.RootElement.TryGetProperty("kid", out var kid)
            || kid.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined);
    }

    [Fact]
    public async Task GetOrderAsync_RetriesBadNonceResponse()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        var orderUrl = new Uri("https://example.com/acme/order/1");
        using var signer = AcmeSigner.CreateP256();
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(
            httpClient,
            directoryUrl,
            new AcmeClientOptions
            {
                BadNonceRetryCount = 1
            });

        AcmeTestSupport.EnqueueDirectory(handler);
        AcmeTestSupport.EnqueueNonce(handler);
        handler.Enqueue(_ => AcmeTestSupport.CreateJsonResponse(
            HttpStatusCode.BadRequest,
            new
            {
                type = AcmeProblemTypes.BadNonce.Value,
                detail = "bad nonce"
            },
            replayNonce: "bm9uY2Uy",
            contentType: "application/problem+json"));
        handler.Enqueue(_ => AcmeTestSupport.CreateJsonResponse(
            HttpStatusCode.OK,
            new
            {
                status = "valid"
            },
            replayNonce: "bm9uY2Uz"));

        var result = await client.GetOrderAsync(AcmeTestSupport.CreateAccountHandle(signer), orderUrl, TestContext.Current.CancellationToken);

        var postRequests = handler.Requests.Where(x => x.Method == HttpMethod.Post).ToArray();
        Assert.Equal(2, postRequests.Length);
        Assert.Single(handler.Requests, x => x.Method == HttpMethod.Head);
        Assert.Equal(AcmeOrderStatuses.Valid, result.Resource.Status);

        using var firstProtectedHeader = postRequests[0].GetProtectedHeaderJson();
        using var secondProtectedHeader = postRequests[1].GetProtectedHeaderJson();
        Assert.Equal("bm9uY2Ux", firstProtectedHeader.RootElement.GetProperty("nonce").GetString());
        Assert.False(string.IsNullOrWhiteSpace(secondProtectedHeader.RootElement.GetProperty("nonce").GetString()));
    }

}
