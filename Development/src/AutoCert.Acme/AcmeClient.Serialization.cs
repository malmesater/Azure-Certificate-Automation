using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

using AutoCert.Acme.Models;

namespace AutoCert.Acme;

public sealed partial class AcmeClient
{
    private static AcmeResult<T> CreateResult<T>(AcmeRawResponse response, T resource)
    {
        return new AcmeResult<T>
        {
            Resource = resource,
            Location = response.Location,
            RetryAfter = response.RetryAfter,
            Links = response.Links
        };
    }

    private static AcmeProtocolException CreateProtocolException(AcmeRawResponse rawResponse, Uri requestUrl)
    {
        var problem = TryDeserializeUtf8<AcmeProblemDetails>(rawResponse.Body);

        return new AcmeProtocolException(
            rawResponse.StatusCode,
            problem?.Detail ?? $"The ACME server returned {(int)rawResponse.StatusCode} ({rawResponse.StatusCode}).",
            requestUrl,
            problem,
            rawResponse.ReplayNonce,
            rawResponse.RetryAfter,
            rawResponse.Links);
    }

    private static byte[] SerializeUtf8<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, s_jsonSerializerOptions);

    private static T DeserializeUtf8<T>(ReadOnlyMemory<byte> data)
    {
        var value = JsonSerializer.Deserialize<T>(data.Span, s_jsonSerializerOptions);

        return value ?? throw new InvalidOperationException($"Unable to deserialize the ACME response as {typeof(T).Name}.");
    }

    private static T? TryDeserializeUtf8<T>(ReadOnlyMemory<byte> data)
    {
        if (data.IsEmpty)
        {
            return default;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(data.Span, s_jsonSerializerOptions);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static string? TryGetSingleHeaderValue(HttpResponseHeaders headers, string name) => headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private static TimeSpan? TryGetRetryAfter(HttpResponseHeaders headers)
    {
        var retryAfter = headers.RetryAfter;

        if (retryAfter is null)
        {
            return null;
        }

        if (retryAfter.Delta is not null)
        {
            return retryAfter.Delta;
        }

        if (retryAfter.Date is not null)
        {
            var delta = retryAfter.Date.Value - DateTimeOffset.UtcNow;
            return delta > TimeSpan.Zero ? delta : TimeSpan.Zero;
        }

        return null;
    }

    private static byte[] ComputeHmac(string algorithm, ReadOnlySpan<byte> key, ReadOnlySpan<byte> data)
    {
        return algorithm switch
        {
            "HS256" => HMACSHA256.HashData(key, data),
            "HS384" => HMACSHA384.HashData(key, data),
            "HS512" => HMACSHA512.HashData(key, data),
            _ => throw new NotSupportedException("Only HS256, HS384, and HS512 external account binding algorithms are supported.")
        };
    }

    private static Uri CreateResourceUrl(Uri baseUrl, string relativePath) => new($"{baseUrl.AbsoluteUri.TrimEnd('/')}/{Uri.EscapeDataString(relativePath)}", UriKind.Absolute);
}
