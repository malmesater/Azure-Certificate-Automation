using System.Buffers.Text;
using System.Text;

using AutoCert.Acme.Internal;
using AutoCert.Acme.Models;

namespace AutoCert.Acme;

public sealed partial class AcmeClient
{
    public async Task<AcmeAccountHandle> CreateAccountAsync(
        AcmeSigner signer,
        AcmeNewAccountRequest request,
        AcmeExternalAccountBindingOptions? externalAccountBinding = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(signer);
        ArgumentNullException.ThrowIfNull(request);

        var directory = await EnsureDirectoryAsync(forceRefresh: false, cancellationToken).ConfigureAwait(false);
        var payload = SerializeUtf8(request);
        var signedPayload = payload;

        if (externalAccountBinding is not null)
        {
            var envelope = DeserializeUtf8<JsonObjectAccountRequest>(payload);
            envelope = envelope with
            {
                ExternalAccountBinding = CreateExternalAccountBinding(directory.NewAccount, externalAccountBinding, signer)
            };

            signedPayload = SerializeUtf8(envelope);
        }

        var response = await SendSignedRequestAsync(
            directory.NewAccount,
            signer,
            keyId: null,
            signedPayload,
            cancellationToken).ConfigureAwait(false);

        var resource = DeserializeUtf8<AcmeAccountResource>(response.Body);
        var location = response.Location ?? throw new AcmeProtocolException(
            response.StatusCode,
            "The ACME server did not return an account URL.",
            directory.NewAccount,
            replayNonce: response.ReplayNonce,
            retryAfter: response.RetryAfter,
            links: response.Links);

        return CreateAccountHandle(location, signer, resource);
    }

    public Task<AcmeAccountHandle> FindAccountAsync(AcmeSigner signer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(signer);

        return CreateAccountAsync(
            signer,
            new AcmeNewAccountRequest
            {
                OnlyReturnExisting = true
            },
            externalAccountBinding: null,
            cancellationToken);
    }

    public async Task<AcmeAccountHandle> GetAccountAsync(AcmeAccountHandle account, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);

        var response = await SendPostAsGetAsync(account.Signer, account.AccountUrl, account.AccountUrl, cancellationToken).ConfigureAwait(false);
        var resource = DeserializeUtf8<AcmeAccountResource>(response.Body);

        return CreateAccountHandle(account, resource);
    }

    public async Task<AcmeAccountHandle> UpdateAccountAsync(
        AcmeAccountHandle account,
        AcmeUpdateAccountRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(request);

        var response = await SendSignedRequestAsync(
            account.AccountUrl,
            account.Signer,
            account.AccountUrl,
            SerializeUtf8(request),
            cancellationToken).ConfigureAwait(false);

        var resource = DeserializeUtf8<AcmeAccountResource>(response.Body);

        return CreateAccountHandle(account, resource);
    }

    public async Task<AcmeAccountHandle> DeactivateAccountAsync(AcmeAccountHandle account, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);

        var response = await SendSignedRequestAsync(
            account.AccountUrl,
            account.Signer,
            account.AccountUrl,
            SerializeUtf8(new AcmeAccountStatusUpdateRequest { Status = AcmeAccountStatuses.Deactivated }),
            cancellationToken).ConfigureAwait(false);

        var resource = DeserializeUtf8<AcmeAccountResource>(response.Body);

        return CreateAccountHandle(account, resource);
    }

    public async Task<AcmeAccountHandle> ChangeAccountKeyAsync(
        AcmeAccountHandle account,
        AcmeSigner newSigner,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(newSigner);

        var directory = await EnsureDirectoryAsync(forceRefresh: false, cancellationToken).ConfigureAwait(false);

        if (directory.KeyChange is null)
        {
            throw new InvalidOperationException("The ACME server does not advertise the keyChange resource.");
        }

        var innerPayload = SerializeUtf8(
            new AcmeKeyChangeRequest
            {
                Account = account.AccountUrl,
                OldKey = account.Signer.ExportJsonWebKey()
            });

        var innerJws = CreateSignedMessage(directory.KeyChange, newSigner, keyId: null, innerPayload, nonce: null);
        var outerPayload = SerializeUtf8(innerJws);

        var response = await SendSignedRequestAsync(
            directory.KeyChange,
            account.Signer,
            account.AccountUrl,
            outerPayload,
            cancellationToken).ConfigureAwait(false);

        var resource = response.Body.Length == 0
            ? account.Account
            : DeserializeUtf8<AcmeAccountResource>(response.Body);

        return CreateAccountHandle(account, resource, newSigner);
    }

    private static AcmeSignedMessage CreateExternalAccountBinding(
        Uri requestUrl,
        AcmeExternalAccountBindingOptions options,
        AcmeSigner signer)
    {
        var protectedHeader = new AcmeExternalAccountProtectedHeader
        {
            Algorithm = options.Algorithm,
            KeyIdentifier = options.KeyIdentifier,
            Url = requestUrl.OriginalString
        };

        var payload = SerializeUtf8(signer.ExportJsonWebKey());
        var protectedHeaderBytes = SerializeUtf8(protectedHeader);
        var protectedHeaderEncoded = Base64Url.EncodeToString(protectedHeaderBytes);
        var payloadEncoded = Base64Url.EncodeToString(payload);
        var signingInput = Encoding.ASCII.GetBytes($"{protectedHeaderEncoded}.{payloadEncoded}");
        var signature = ComputeHmac(options.Algorithm, options.HmacKey.Span, signingInput);

        return new AcmeSignedMessage
        {
            Protected = protectedHeaderEncoded,
            Payload = payloadEncoded,
            Signature = Base64Url.EncodeToString(signature)
        };
    }

    private static AcmeAccountHandle CreateAccountHandle(Uri accountUrl, AcmeSigner signer, AcmeAccountResource resource)
    {
        return new AcmeAccountHandle
        {
            AccountUrl = accountUrl,
            Signer = signer,
            Account = resource
        };
    }

    private static AcmeAccountHandle CreateAccountHandle(AcmeAccountHandle account, AcmeAccountResource resource, AcmeSigner? signer = null) => CreateAccountHandle(account.AccountUrl, signer ?? account.Signer, resource);
}
