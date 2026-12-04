using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

using AutoCert.Acme.Internal;
using AutoCert.Acme.Models;

namespace AutoCert.Acme;

public sealed partial class AcmeClient
{
    private async Task<AcmeRawResponse> SendPostAsGetAsync(
        AcmeSigner signer,
        Uri accountUrl,
        Uri requestUrl,
        CancellationToken cancellationToken,
        string? accept = null)
    {
        return await SendSignedRequestAsync(
            requestUrl,
            signer,
            accountUrl,
            payload: ReadOnlyMemory<byte>.Empty,
            cancellationToken,
            accept).ConfigureAwait(false);
    }

    private async Task<AcmeRawResponse> SendSignedRequestAsync(
        Uri requestUrl,
        AcmeSigner signer,
        Uri? keyId,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken,
        string? accept = null)
    {
        for (var attempt = 0; ; attempt++)
        {
            var nonce = await GetNonceAsync(cancellationToken).ConfigureAwait(false);
            var message = CreateSignedMessage(requestUrl, signer, keyId, payload, nonce);
            var contentBytes = SerializeUtf8(message);
            using var request = new HttpRequestMessage(HttpMethod.Post, requestUrl);

            request.Content = new ByteArrayContent(contentBytes);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue(JoseMediaType);

            if (!string.IsNullOrWhiteSpace(accept))
            {
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
            }

            ApplyStandardHeaders(request);

            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            var rawResponse = await ToRawResponseAsync(response, cancellationToken).ConfigureAwait(false);
            _nonceStore.Add(rawResponse.ReplayNonce);

            if (response.IsSuccessStatusCode)
            {
                return rawResponse;
            }

            var exception = CreateProtocolException(rawResponse, requestUrl);

            if (exception.IsBadNonce && attempt < _options.BadNonceRetryCount)
            {
                continue;
            }

            throw exception;
        }
    }

    private async Task<string> GetNonceAsync(CancellationToken cancellationToken)
    {
        if (_nonceStore.TryTake(out var existingNonce))
        {
            return existingNonce;
        }

        var directory = await EnsureDirectoryAsync(forceRefresh: false, cancellationToken).ConfigureAwait(false);
        var response = await SendBootstrapRequestAsync(HttpMethod.Head, directory.NewNonce, cancellationToken).ConfigureAwait(false);

        return response.ReplayNonce ?? throw new AcmeProtocolException(
            response.StatusCode,
            "The ACME server did not provide a Replay-Nonce header.",
            directory.NewNonce,
            replayNonce: response.ReplayNonce,
            retryAfter: response.RetryAfter,
            links: response.Links);
    }

    private async Task<AcmeRawResponse> SendBootstrapRequestAsync(HttpMethod method, Uri requestUrl, CancellationToken cancellationToken, string? accept = null)
    {
        ThrowIfDisposed();

        using var request = new HttpRequestMessage(method, requestUrl);

        if (!string.IsNullOrWhiteSpace(accept))
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        }

        ApplyStandardHeaders(request);

        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        var rawResponse = await ToRawResponseAsync(response, cancellationToken).ConfigureAwait(false);

        if (response.IsSuccessStatusCode)
        {
            return rawResponse;
        }

        throw CreateProtocolException(rawResponse, requestUrl);
    }

    private AcmeSignedMessage CreateSignedMessage(Uri requestUrl, AcmeSigner signer, Uri? keyId, ReadOnlyMemory<byte> payload, string? nonce)
    {
        var protectedHeader = new AcmeProtectedHeader
        {
            Algorithm = signer.Algorithm,
            JsonWebKey = keyId is null ? signer.ExportJsonWebKey() : null,
            KeyIdentifier = keyId?.OriginalString,
            Nonce = nonce,
            Url = requestUrl.OriginalString
        };

        var protectedHeaderBytes = SerializeUtf8(protectedHeader);
        var protectedHeaderEncoded = Base64Url.EncodeToString(protectedHeaderBytes);
        var payloadEncoded = payload.Length == 0 ? string.Empty : Base64Url.EncodeToString(payload.Span);
        var signingInput = Encoding.ASCII.GetBytes($"{protectedHeaderEncoded}.{payloadEncoded}");
        var signature = signer.SignData(signingInput);

        return new AcmeSignedMessage
        {
            Protected = protectedHeaderEncoded,
            Payload = payloadEncoded,
            Signature = Base64Url.EncodeToString(signature)
        };
    }

    private void ApplyStandardHeaders(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("User-Agent", _options.UserAgent);

        if (!string.IsNullOrWhiteSpace(_options.AcceptLanguage))
        {
            request.Headers.TryAddWithoutValidation("Accept-Language", _options.AcceptLanguage);
        }
    }

    private async Task<AcmeRawResponse> ToRawResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var replayNonce = TryGetSingleHeaderValue(response.Headers, "Replay-Nonce");

        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);

        return new AcmeRawResponse
        {
            StatusCode = response.StatusCode,
            Location = response.Headers.Location,
            ReplayNonce = replayNonce,
            RetryAfter = TryGetRetryAfter(response.Headers),
            Links = AcmeHeaderParser.ParseLinkHeaders(response.Headers),
            ContentType = response.Content.Headers.ContentType,
            Body = body
        };
    }

    private sealed class AcmeRawResponse
    {
        public required HttpStatusCode StatusCode { get; init; }

        public required ReadOnlyMemory<byte> Body { get; init; }

        public string? ReplayNonce { get; init; }

        public Uri? Location { get; init; }

        public TimeSpan? RetryAfter { get; init; }

        public IReadOnlyList<AcmeLinkHeader> Links { get; init; } = [];

        public MediaTypeHeaderValue? ContentType { get; init; }
    }
}
