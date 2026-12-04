using System.Net;

using AutoCert.Acme.Models;

using Xunit;

namespace AutoCert.Acme.Tests;

public sealed class AcmeClientTests
{
    [Fact]
    public async Task GetDirectoryAsync_CachesDirectoryResponse()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        var newNonceUrl = new Uri("https://example.com/acme/new-nonce");
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(httpClient, directoryUrl);

        AcmeTestSupport.EnqueueDirectory(
            handler,
            newNonce: newNonceUrl,
            profiles: new Dictionary<string, string>
            {
                ["tlsserver"] = "TLS Server"
            });

        var first = await client.GetDirectoryAsync(TestContext.Current.CancellationToken);
        var second = await client.GetDirectoryAsync(TestContext.Current.CancellationToken);

        Assert.Same(first, second);
        Assert.Equal("TLS Server", first.Metadata?.Profiles["tlsserver"]);
        Assert.Single(handler.Requests, x => x.Method == HttpMethod.Get);
    }

    [Fact]
    public async Task CreateAccountAsync_WithExternalAccountBinding_EmbedsBindingPayload()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        var newNonceUrl = new Uri("https://example.com/acme/new-nonce");
        var newAccountUrl = new Uri("https://example.com/acme/new-account");
        var accountUrl = new Uri("https://example.com/acme/account/1");
        using var signer = AcmeSigner.CreateP256();
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(httpClient, directoryUrl);

        AcmeTestSupport.EnqueueDirectory(handler, newNonce: newNonceUrl, newAccount: newAccountUrl);
        AcmeTestSupport.EnqueueNonce(handler);
        handler.Enqueue(_ => AcmeTestSupport.CreateJsonResponse(
            HttpStatusCode.Created,
            new
            {
                status = "valid"
            },
            replayNonce: "bm9uY2Uy",
            location: accountUrl));

        var result = await client.CreateAccountAsync(signer, new AcmeNewAccountRequest
        {
            Contact = ["mailto:admin@example.com"],
            TermsOfServiceAgreed = true
        }, new AcmeExternalAccountBindingOptions
        {
            KeyIdentifier = "kid-1",
            HmacKey = "secret-key"u8.ToArray(),
            Algorithm = "HS256"
        }, TestContext.Current.CancellationToken);

        var accountRequest = Assert.Single(handler.Requests, x => x.Method == HttpMethod.Post);
        using var payload = accountRequest.GetPayloadJson();
        using var protectedHeader = accountRequest.GetProtectedHeaderJson();
        var contact = payload.RootElement.GetProperty("contact");

        Assert.Equal("mailto:admin@example.com", Assert.Single(contact.EnumerateArray()).GetString());
        Assert.True(payload.RootElement.TryGetProperty("externalAccountBinding", out var externalAccountBinding));
        Assert.Equal(accountUrl, result.AccountUrl);
        Assert.Equal(AcmeAccountStatuses.Valid, result.Account.Status);
        Assert.False(string.IsNullOrWhiteSpace(externalAccountBinding.GetProperty("protected").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(externalAccountBinding.GetProperty("payload").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(externalAccountBinding.GetProperty("signature").GetString()));

        // Outer JWS protected header must have jwk but NOT kid (RFC 8555 §7.3.4)
        Assert.True(protectedHeader.RootElement.TryGetProperty("jwk", out _), "Outer JWS must contain jwk for new account creation");
        Assert.False(protectedHeader.RootElement.TryGetProperty("kid", out _), "Outer JWS must not contain kid for new account creation");
    }

    [Fact]
    public async Task FindAccountAsync_SendsOnlyReturnExistingPayload()
    {
        var directoryUrl = new Uri("https://example.com/acme/directory");
        var accountUrl = new Uri("https://example.com/acme/account/1");
        using var signer = AcmeSigner.CreateP256();
        using var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new AcmeClient(httpClient, directoryUrl);

        AcmeTestSupport.EnqueueDirectory(handler);
        AcmeTestSupport.EnqueueNonce(handler);
        handler.Enqueue(_ => AcmeTestSupport.CreateJsonResponse(
            HttpStatusCode.OK,
            new { status = "valid" },
            replayNonce: "bm9uY2Uy",
            location: accountUrl));

        var result = await client.FindAccountAsync(signer, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests, x => x.Method == HttpMethod.Post);
        using var payload = request.GetPayloadJson();
        Assert.True(payload.RootElement.GetProperty("onlyReturnExisting").GetBoolean());
        Assert.Equal(accountUrl, result.AccountUrl);
    }

    [Fact]
    public async Task GetAccountAsync_UsesPostAsGetAgainstAccountUrl()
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
            contact = new[] { "mailto:updated@example.com" }
        }, replayNonce: "bm9uY2Uy"));

        var result = await client.GetAccountAsync(account, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests, x => x.Method == HttpMethod.Post);
        Assert.Equal(account.AccountUrl, request.RequestUri);
        Assert.Equal(string.Empty, request.GetSignedMessage().Payload);
        Assert.Equal("mailto:updated@example.com", Assert.Single(result.Account.Contact!));
    }

    [Fact]
    public async Task GetAccountAsync_PreservesNullContactResponse()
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
            contact = (string[]?)null
        }, replayNonce: "bm9uY2Uy"));

        var result = await client.GetAccountAsync(account, TestContext.Current.CancellationToken);

        Assert.Null(result.Account.Contact);
    }

}
