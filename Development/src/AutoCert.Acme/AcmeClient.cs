using System.Text.Json;

using AutoCert.Acme.Internal;
using AutoCert.Acme.Models;

namespace AutoCert.Acme;

/// <summary>
/// A minimal, dependency-free ACME v2 (RFC 8555) protocol client: directory discovery, account
/// management, orders, authorizations/challenges, certificate download and revocation.
/// </summary>
/// <remarks>
/// Split across partial files by concern — <c>.Account</c>, <c>.Orders</c>,
/// <c>.Authorizations</c>, <c>.Certificates</c> for the protocol surface, and
/// <c>.Transport</c>/<c>.Serialization</c> for the JWS-signed HTTP plumbing underneath them.
/// This file holds construction, lifetime, and directory discovery.
/// </remarks>
public sealed partial class AcmeClient : IDisposable
{
    private const string JsonMediaType = "application/json";
    private const string JoseMediaType = "application/jose+json";
    private const string PemCertificateChainMediaType = "application/pem-certificate-chain";

    private static readonly JsonSerializerOptions s_jsonSerializerOptions = AcmeJsonSerializerContext.Default.Options;

    private readonly HttpClient _httpClient;
    private readonly Uri _directoryUrl;
    private readonly AcmeClientOptions _options;
    private readonly AcmeNonceStore _nonceStore = new();
    private readonly SemaphoreSlim _directoryLock = new(1, 1);
    private readonly bool _ownsHttpClient;

    private AcmeDirectoryResource? _directory;
    private bool _disposed;

    public AcmeClient(Uri directoryUrl, AcmeClientOptions? options = null)
        : this(new HttpClient(), directoryUrl, options, ownsHttpClient: true)
    {
    }

    public AcmeClient(HttpClient httpClient, Uri directoryUrl, AcmeClientOptions? options = null)
        : this(httpClient, directoryUrl, options, ownsHttpClient: false)
    {
    }

    private AcmeClient(HttpClient httpClient, Uri directoryUrl, AcmeClientOptions? options, bool ownsHttpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(directoryUrl);

        if (!directoryUrl.IsAbsoluteUri)
        {
            throw new ArgumentException("The ACME directory URL must be absolute.", nameof(directoryUrl));
        }

        _httpClient = httpClient;
        _directoryUrl = directoryUrl;
        _options = options ?? new AcmeClientOptions();
        _ownsHttpClient = ownsHttpClient;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _directoryLock.Dispose();

        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    public async Task<AcmeDirectoryResource> GetDirectoryAsync(CancellationToken cancellationToken = default) => await EnsureDirectoryAsync(forceRefresh: false, cancellationToken).ConfigureAwait(false);

    private async Task<AcmeDirectoryResource> EnsureDirectoryAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();

        if (!forceRefresh && _directory is not null)
        {
            return _directory;
        }

        await _directoryLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (!forceRefresh && _directory is not null)
            {
                return _directory;
            }

            var response = await SendBootstrapRequestAsync(HttpMethod.Get, _directoryUrl, cancellationToken).ConfigureAwait(false);
            _directory = DeserializeUtf8<AcmeDirectoryResource>(response.Body);

            return _directory;
        }
        finally
        {
            _directoryLock.Release();
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
