using AutoCert.Acme.Internal;
using AutoCert.Acme.Models;

namespace AutoCert.Acme;

public sealed partial class AcmeClient
{
    public async Task<AcmeResult<AcmeAuthorizationResource>> CreateAuthorizationAsync(
        AcmeAccountHandle account,
        AcmeNewAuthorizationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(request);

        var directory = await EnsureDirectoryAsync(forceRefresh: false, cancellationToken).ConfigureAwait(false);

        if (directory.NewAuthorization is null)
        {
            throw new InvalidOperationException("The ACME server does not advertise the newAuthz resource.");
        }

        var response = await SendSignedRequestAsync(
            directory.NewAuthorization,
            account.Signer,
            account.AccountUrl,
            SerializeUtf8(request),
            cancellationToken).ConfigureAwait(false);

        return CreateResult(response, DeserializeUtf8<AcmeAuthorizationResource>(response.Body));
    }

    public async Task<AcmeResult<AcmeAuthorizationResource>> GetAuthorizationAsync(
        AcmeAccountHandle account,
        Uri authorizationUrl,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(authorizationUrl);

        var response = await SendPostAsGetAsync(account.Signer, account.AccountUrl, authorizationUrl, cancellationToken).ConfigureAwait(false);

        return CreateResult(response, DeserializeUtf8<AcmeAuthorizationResource>(response.Body));
    }

    public async Task<AcmeResult<AcmeAuthorizationResource>> DeactivateAuthorizationAsync(
        AcmeAccountHandle account,
        Uri authorizationUrl,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(authorizationUrl);

        var response = await SendSignedRequestAsync(
            authorizationUrl,
            account.Signer,
            account.AccountUrl,
            SerializeUtf8(new AcmeAuthorizationStatusUpdateRequest { Status = AcmeAuthorizationStatuses.Deactivated }),
            cancellationToken).ConfigureAwait(false);

        return CreateResult(response, DeserializeUtf8<AcmeAuthorizationResource>(response.Body));
    }

    public async Task<AcmeResult<AcmeChallengeResource>> GetChallengeAsync(
        AcmeAccountHandle account,
        Uri challengeUrl,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(challengeUrl);

        var response = await SendPostAsGetAsync(account.Signer, account.AccountUrl, challengeUrl, cancellationToken).ConfigureAwait(false);

        return CreateResult(response, DeserializeUtf8<AcmeChallengeResource>(response.Body));
    }

    public async Task<AcmeResult<AcmeChallengeResource>> AnswerChallengeAsync(
        AcmeAccountHandle account,
        Uri challengeUrl,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(challengeUrl);

        var response = await SendSignedRequestAsync(
            challengeUrl,
            account.Signer,
            account.AccountUrl,
            SerializeUtf8(new AcmeEmptyObject()),
            cancellationToken).ConfigureAwait(false);

        return CreateResult(response, DeserializeUtf8<AcmeChallengeResource>(response.Body));
    }
}
