using AutoCert.Entra;

using Microsoft.Graph.Models;

namespace AutoCert.App.Services.Entra;

public sealed partial class GraphEntraDirectoryService
{
    /// <summary>
    /// Appends a new <c>AsymmetricX509Cert</c>/<c>Verify</c> keyCredential built from
    /// <paramref name="certificateBytes"/> (a Key Vault certificate's public, DER-encoded bytes —
    /// never a private key) to <paramref name="target"/>'s existing keyCredentials, via PATCH.
    /// Returns the new entry's Graph-assigned <c>keyId</c>, resolved by re-reading the collection
    /// and matching on <paramref name="displayName"/> (PATCH responses don't echo it back).
    /// </summary>
    private async Task<string> AddKeyCredentialAsync(
        EntraCredentialTarget target,
        byte[] certificateBytes,
        string displayName,
        DateTimeOffset startDateTime,
        DateTimeOffset endDateTime,
        CancellationToken cancellationToken)
    {
        var existingKeyCredentials = await GetKeyCredentialsAsync(target, cancellationToken).ConfigureAwait(false);

        var newCredential = new KeyCredential
        {
            Type = "AsymmetricX509Cert",
            Usage = "Verify",
            Key = certificateBytes,
            DisplayName = displayName,
            StartDateTime = startDateTime,
            EndDateTime = endDateTime
        };

        var updatedKeyCredentials = existingKeyCredentials.Append(newCredential).ToList();

        await PatchKeyCredentialsAsync(target, updatedKeyCredentials, cancellationToken).ConfigureAwait(false);

        // Azure AD/Graph directory replication is eventually consistent: an immediate re-read
        // right after the PATCH can still miss the entry that was just written. Retry the read
        // a few times with a short delay before giving up.
        KeyCredential? addedCredential = null;
        for (var attempt = 1; attempt <= 5 && addedCredential is null; attempt++)
        {
            var refreshedKeyCredentials = await GetKeyCredentialsAsync(target, cancellationToken).ConfigureAwait(false);
            addedCredential = refreshedKeyCredentials.LastOrDefault(k => k.DisplayName == displayName);

            if (addedCredential is null && attempt < 5)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt), cancellationToken).ConfigureAwait(false);
            }
        }

        if (addedCredential is null)
        {
            throw new InvalidOperationException("Graph did not return the newly added certificate credential.");
        }

        return addedCredential.KeyId?.ToString() ?? string.Empty;
    }

    /// <summary>Removes a single keyCredential (by keyId) from <paramref name="target"/> via PATCH, preserving every other entry.</summary>
    private async Task RemoveKeyCredentialAsync(EntraCredentialTarget target, Guid keyId, CancellationToken cancellationToken)
    {
        var existingKeyCredentials = await GetKeyCredentialsAsync(target, cancellationToken).ConfigureAwait(false);
        var remainingKeyCredentials = existingKeyCredentials.Where(k => k.KeyId != keyId).ToList();

        if (remainingKeyCredentials.Count == existingKeyCredentials.Count)
        {
            // Already gone (e.g. a previous attempt PATCHed successfully but failed to persist
            // the bookkeeping afterwards) — nothing left to do.
            return;
        }

        await PatchKeyCredentialsAsync(target, remainingKeyCredentials, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the full keyCredentials collection, including each entry's raw certificate bytes.
    /// The <c>key</c> property is only ever populated on a single-object <c>GET</c> with an
    /// explicit <c>$select</c> — list/collection responses (and PATCH responses) always return it
    /// as <c>null</c>. Required here because PATCHing keyCredentials replaces the whole collection,
    /// so every untouched existing entry must be round-tripped with its real key bytes intact.
    /// </summary>
    private async Task<List<KeyCredential>> GetKeyCredentialsAsync(EntraCredentialTarget target, CancellationToken cancellationToken)
    {
        var writeClient = GetWriteClient(target);

        if (target.Kind == EntraCredentialKind.AppRegistration)
        {
            var application = await writeClient.Applications[target.ObjectId].GetAsync(config =>
            {
                config.QueryParameters.Select = ["keyCredentials"];
            }, cancellationToken).ConfigureAwait(false);

            return application?.KeyCredentials?.ToList() ?? [];
        }

        var servicePrincipal = await writeClient.ServicePrincipals[target.ObjectId].GetAsync(config =>
        {
            config.QueryParameters.Select = ["keyCredentials"];
        }, cancellationToken).ConfigureAwait(false);

        return servicePrincipal?.KeyCredentials?.ToList() ?? [];
    }

    /// <summary>Replaces the entire keyCredentials collection on <paramref name="target"/> via PATCH — see <see cref="GetKeyCredentialsAsync"/> for why callers must always pass the full, merged collection.</summary>
    private async Task PatchKeyCredentialsAsync(EntraCredentialTarget target, List<KeyCredential> keyCredentials, CancellationToken cancellationToken)
    {
        var writeClient = GetWriteClient(target);

        if (target.Kind == EntraCredentialKind.AppRegistration)
        {
            await writeClient.Applications[target.ObjectId]
                .PatchAsync(new Application { KeyCredentials = keyCredentials }, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            await writeClient.ServicePrincipals[target.ObjectId]
                .PatchAsync(new ServicePrincipal { KeyCredentials = keyCredentials }, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
