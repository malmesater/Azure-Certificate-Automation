using System.Net;
using System.Text.Json;

using AutoCert.Acme.Models;

using Xunit;

namespace AutoCert.Acme.Tests;

public sealed class AcmeClientAccountUpdateTests
{
    [Fact]
    public async Task UpdateAccountAsync_SendsContactPayloadWithAccountKid()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        using var signer = AcmeSigner.CreateP256();
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(httpClient, directoryUrl);
        var account = AcmeTestSupport.CreateAccountHandle(signer);

        AcmeTestSupport.EnqueueDirectory(handler);
        AcmeTestSupport.EnqueueNonce(handler);
        handler.Enqueue(_ => AcmeTestSupport.CreateJsonResponse(HttpStatusCode.OK, new
        {
            status = "valid",
            contact = new[] { "mailto:new@example.com" }
        }, replayNonce: "bm9uY2Uy"));

        var result = await client.UpdateAccountAsync(account, new AcmeUpdateAccountRequest { Contact = ["mailto:new@example.com"] }, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests, x => x.Method == HttpMethod.Post);
        using var payload = request.GetPayloadJson();
        using var protectedHeader = request.GetProtectedHeaderJson();
        Assert.Equal("mailto:new@example.com", Assert.Single(payload.RootElement.GetProperty("contact").EnumerateArray()).GetString());
        Assert.Equal(account.AccountUrl.OriginalString, protectedHeader.RootElement.GetProperty("kid").GetString());
        Assert.Equal("mailto:new@example.com", Assert.Single(result.Account.Contact!));
    }

    [Fact]
    public async Task UpdateAccountAsync_UsesResponseNonceForNextChallengeRequest()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        var challengeUrl = new Uri("https://example.com/acme/challenge/1");
        using var signer = AcmeSigner.CreateP256();
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(httpClient, directoryUrl);
        var account = AcmeTestSupport.CreateAccountHandle(signer);

        AcmeTestSupport.EnqueueDirectory(handler);
        AcmeTestSupport.EnqueueNonce(handler, "bm9uY2Ux");
        handler.Enqueue(_ => AcmeTestSupport.CreateJsonResponse(HttpStatusCode.OK, new
        {
            status = "valid",
            contact = new[] { "mailto:new@example.com" }
        }, replayNonce: "bm9uY2Uy"));
        handler.Enqueue(_ => AcmeTestSupport.CreateJsonResponse(
            HttpStatusCode.OK,
            new { type = "dns-01", url = challengeUrl, status = "pending" },
            replayNonce: "bm9uY2Uz"));

        account = await client.UpdateAccountAsync(account, new AcmeUpdateAccountRequest { Contact = ["mailto:new@example.com"] }, TestContext.Current.CancellationToken);
        await client.AnswerChallengeAsync(account, challengeUrl, TestContext.Current.CancellationToken);

        var postRequests = handler.Requests.Where(x => x.Method == HttpMethod.Post).ToArray();
        Assert.Equal(2, postRequests.Length);
        Assert.Single(handler.Requests, x => x.Method == HttpMethod.Head);

        using var accountProtectedHeader = postRequests[0].GetProtectedHeaderJson();
        using var challengeProtectedHeader = postRequests[1].GetProtectedHeaderJson();
        Assert.Equal("bm9uY2Ux", accountProtectedHeader.RootElement.GetProperty("nonce").GetString());
        Assert.Equal("bm9uY2Uy", challengeProtectedHeader.RootElement.GetProperty("nonce").GetString());
    }

    [Fact]
    public async Task UpdateAccountAsync_UsesResponseNonceForNextCertificateRequest()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        var certificateUrl = new Uri("https://example.com/acme/cert/1");
        using var signer = AcmeSigner.CreateP256();
        using var certificate = AcmeTestSupport.CreateCertificate();
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(httpClient, directoryUrl);
        var account = AcmeTestSupport.CreateAccountHandle(signer);

        AcmeTestSupport.EnqueueDirectory(handler);
        AcmeTestSupport.EnqueueNonce(handler, "bm9uY2Ux");
        handler.Enqueue(_ => AcmeTestSupport.CreateJsonResponse(HttpStatusCode.OK, new
        {
            status = "valid",
            contact = new[] { "mailto:new@example.com" }
        }, replayNonce: "bm9uY2Uy"));
        handler.Enqueue(_ => AcmeTestSupport.CreateResponse(
            HttpStatusCode.OK,
            certificate.ExportCertificatePem(),
            AcmeTestSupport.PemCertificateChainMediaType,
            replayNonce: "bm9uY2Uz"));

        account = await client.UpdateAccountAsync(account, new AcmeUpdateAccountRequest { Contact = ["mailto:new@example.com"] }, TestContext.Current.CancellationToken);
        await client.DownloadCertificateAsync(account, certificateUrl, TestContext.Current.CancellationToken);

        var postRequests = handler.Requests.Where(x => x.Method == HttpMethod.Post).ToArray();
        Assert.Equal(2, postRequests.Length);
        Assert.Single(handler.Requests, x => x.Method == HttpMethod.Head);

        using var accountProtectedHeader = postRequests[0].GetProtectedHeaderJson();
        using var certificateProtectedHeader = postRequests[1].GetProtectedHeaderJson();
        Assert.Equal("bm9uY2Ux", accountProtectedHeader.RootElement.GetProperty("nonce").GetString());
        Assert.Equal("bm9uY2Uy", certificateProtectedHeader.RootElement.GetProperty("nonce").GetString());
    }

    [Fact]
    public async Task DeactivateAccountAsync_SendsDeactivatedStatus()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        using var signer = AcmeSigner.CreateP256();
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(httpClient, directoryUrl);
        var account = AcmeTestSupport.CreateAccountHandle(signer);

        AcmeTestSupport.EnqueueDirectory(handler);
        AcmeTestSupport.EnqueueNonce(handler);
        handler.Enqueue(_ => AcmeTestSupport.CreateJsonResponse(HttpStatusCode.OK, new { status = "deactivated" }, replayNonce: "bm9uY2Uy"));

        var result = await client.DeactivateAccountAsync(account, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests, x => x.Method == HttpMethod.Post);
        using var payload = request.GetPayloadJson();
        Assert.Equal("deactivated", payload.RootElement.GetProperty("status").GetString());
        Assert.Equal(AcmeAccountStatuses.Deactivated, result.Account.Status);
    }

    [Fact]
    public async Task ChangeAccountKeyAsync_SendsNestedJwsToKeyChangeEndpoint()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        var keyChangeUrl = new Uri("https://example.com/acme/key-change");
        using var oldSigner = AcmeSigner.CreateP256();
        using var newSigner = AcmeSigner.CreateP256();
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(httpClient, directoryUrl);
        var account = AcmeTestSupport.CreateAccountHandle(oldSigner);

        AcmeTestSupport.EnqueueDirectory(handler, keyChange: keyChangeUrl);
        AcmeTestSupport.EnqueueNonce(handler);
        handler.Enqueue(_ => AcmeTestSupport.CreateResponse(HttpStatusCode.OK, string.Empty, contentType: "application/json", replayNonce: "bm9uY2Uy"));

        var result = await client.ChangeAccountKeyAsync(account, newSigner, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests, x => x.Method == HttpMethod.Post);
        using var outerProtectedHeader = request.GetProtectedHeaderJson();
        using var outerPayload = request.GetPayloadJson();
        var innerJws = JsonSerializer.Deserialize<AcmeSignedMessage>(outerPayload.RootElement.GetRawText());
        Assert.NotNull(innerJws);
        using var innerProtectedHeader = JsonDocument.Parse(AcmeTestSupport.DecodeBase64UrlUtf8(innerJws.Protected));
        using var innerPayload = JsonDocument.Parse(AcmeTestSupport.DecodeBase64UrlUtf8(innerJws.Payload));

        Assert.Equal(keyChangeUrl, request.RequestUri);
        Assert.Equal(account.AccountUrl.OriginalString, outerProtectedHeader.RootElement.GetProperty("kid").GetString());
        Assert.Equal(newSigner.Algorithm, innerProtectedHeader.RootElement.GetProperty("alg").GetString());
        Assert.Equal(keyChangeUrl.OriginalString, innerProtectedHeader.RootElement.GetProperty("url").GetString());
        Assert.True(innerProtectedHeader.RootElement.TryGetProperty("jwk", out _));
        Assert.True(
            !innerProtectedHeader.RootElement.TryGetProperty("kid", out var innerKid)
            || innerKid.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined);
        Assert.True(
            !innerProtectedHeader.RootElement.TryGetProperty("nonce", out var innerNonce)
            || innerNonce.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined);
        Assert.Equal(account.AccountUrl.OriginalString, innerPayload.RootElement.GetProperty("account").GetString());
        Assert.Equal("EC", innerPayload.RootElement.GetProperty("oldKey").GetProperty("kty").GetString());
        Assert.Same(newSigner, result.Signer);
    }

}
