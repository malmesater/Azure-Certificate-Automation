using AutoCert.Acme;
using AutoCert.Acme.Models;
using AutoCert.App.Infrastructure;
using AutoCert.App.Options;

using Microsoft.Extensions.Options;

namespace AutoCert.App.Acme;

public sealed class AcmeClientFactory(IOptions<AutoCertOptions> options, IAcmeStateStore stateStore) : IDisposable
{
    private readonly AutoCertOptions _options = options.Value;
    private readonly SemaphoreSlim _clientContextLock = new(1, 1);
    private readonly Dictionary<string, AcmeClientContext> _clientContexts = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    // accountId selects which configured ACME account (EAB credential set) to use — see
    // AcmeAccountOptions. Null resolves to the default account (AutoCertOptions.GetAccountOrDefault).
    // Some CAs require a separate account per certificate product, so a process
    // may end up holding one live client/account per accountId at once.
    public async Task<AcmeClientContext> CreateClientAsync(string? accountId = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var account = _options.GetAccountOrDefault(accountId)
            ?? throw new PreconditionException("No ACME account is configured. Configure one via the Settings page first.");

        await _clientContextLock.WaitAsync();

        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_clientContexts.TryGetValue(account.Id, out var existing))
            {
                return existing;
            }

            var created = await CreateClientCoreAsync(account);

            _clientContexts[account.Id] = created;

            return created;
        }
        finally
        {
            _clientContextLock.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _clientContextLock.Dispose();

        foreach (var context in _clientContexts.Values)
        {
            context.Dispose();
        }
    }

    private async Task<AcmeClientContext> CreateClientCoreAsync(AcmeAccountOptions account)
    {
        var endpoint = _options.RequireEndpoint();

        // The pre-existing single account always resolves to Id "legacy", whose prefix is empty —
        // so its state path is byte-for-byte identical to what this app has always used
        // ("account.json"/"account_key.json"), with no migration step needed. Every other account
        // gets its own namespaced pair so multiple accounts on the same endpoint don't collide.
        var pathPrefix = account.Id == "legacy" ? "" : $"{account.Id}/";
        var accountDetailsPath = $"{pathPrefix}account.json";
        var accountKeyPath = $"{pathPrefix}account_key.json";

        var accountDetails = await stateStore.LoadAsync<AccountDetails>(accountDetailsPath);
        var accountKey = await stateStore.LoadAsync<AccountKey>(accountKeyPath);
        var contacts = GetContacts();
        var isNewAccountKey = false;

        if (accountKey is null)
        {
            if (accountDetails is not null)
            {
                throw new PreconditionException("The ACME account exists, but its private key could not be found.");
            }

            accountKey = AccountKey.CreateDefault();
            isNewAccountKey = true;
        }

        var signer = accountKey.GenerateSigner();
        var client = new AcmeClient(
            endpoint,
            new AcmeClientOptions
            {
                UserAgent = $"AutoCert/{Constants.ApplicationVersion}"
            });
        var directory = await client.GetDirectoryAsync();
        AcmeAccountHandle accountHandle;

        if (accountDetails is null)
        {
            var externalAccountBinding = CreateExternalAccountBinding(account);

            if (externalAccountBinding is null && (directory.Metadata?.ExternalAccountRequired ?? false))
            {
                throw new PreconditionException("This ACME endpoint requires External Account Binding (EAB). Configure EAB credentials and try again.");
            }

            accountHandle = await client.CreateAccountAsync(
                signer,
                new AcmeNewAccountRequest
                {
                    Contact = contacts,
                    TermsOfServiceAgreed = true
                },
                externalAccountBinding);
            accountDetails = AccountDetails.FromAccountHandle(accountHandle, directory.Metadata?.TermsOfService);

            if (isNewAccountKey)
            {
                await stateStore.SaveAsync(accountKey, accountKeyPath);
            }

            await stateStore.SaveAsync(accountDetails, accountDetailsPath);
        }
        else
        {
            accountHandle = accountDetails.ToAccountHandle(signer);
        }

        return new AcmeClientContext
        {
            Client = client,
            Directory = directory,
            Signer = signer,
            Account = accountHandle
        };
    }

    private static AcmeExternalAccountBindingOptions? CreateExternalAccountBinding(AcmeAccountOptions account)
    {
        if (string.IsNullOrEmpty(account.KeyId) || string.IsNullOrEmpty(account.HmacKey))
        {
            return null;
        }

        return AcmeExternalAccountBindingOptions.FromBase64Url(account.KeyId, account.HmacKey, account.Algorithm);
    }

    private string[] GetContacts() =>
        [$"mailto:{_options.Contacts ?? throw new PreconditionException("The ACME contact e-mail is not configured. Configure it via the Settings page first.")}"];
}
