using AutoCert.Entra;

using Microsoft.Graph;
using Microsoft.Graph.Models;

namespace AutoCert.App.Services.Entra;

public sealed partial class GraphEntraDirectoryService
{
    /// <summary>
    /// Batch-resolves display name/mail for a set of owner object ids via Microsoft Graph's
    /// <c>POST /directoryObjects/getByIds</c> action — the only way to get those fields, since
    /// the <c>owners($select=...)</c> expand used by <see cref="GetAllApplicationsAsync"/>/
    /// <see cref="GetAllServicePrincipalsAsync"/> only ever returns each owner's <c>id</c> (see
    /// <see cref="s_ownersExpand"/>'s remarks). Chunked at Graph's 1,000-id-per-call limit.
    /// Deliberately never throws — a resolution failure (e.g. the caller lacks <c>User.Read.All</c>)
    /// just means those owners fall back to id-only display, same as an unresolved id.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, DirectoryObject>> ResolveOwnerDetailsAsync(
        GraphServiceClient client, IEnumerable<string> ownerIds, CancellationToken cancellationToken)
    {
        var distinctIds = ownerIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var resolved = new Dictionary<string, DirectoryObject>(StringComparer.OrdinalIgnoreCase);

        if (distinctIds.Count == 0)
        {
            return resolved;
        }

        for (var i = 0; i < distinctIds.Count; i += GetByIdsBatchSize)
        {
            var chunk = distinctIds.Skip(i).Take(GetByIdsBatchSize).ToList();

            try
            {
                var response = await client.DirectoryObjects.GetByIds.PostAsGetByIdsPostResponseAsync(
                    new Microsoft.Graph.DirectoryObjects.GetByIds.GetByIdsPostRequestBody { Ids = chunk },
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                foreach (var directoryObject in response?.Value ?? [])
                {
                    if (!string.IsNullOrEmpty(directoryObject.Id))
                    {
                        resolved[directoryObject.Id] = directoryObject;
                    }
                }
            }
            catch (Exception ex)
            {
                LogOwnerResolutionFailed(_logger, ex, chunk.Count);
            }
        }

        return resolved;
    }

    /// <summary>
    /// Maps Graph's polymorphic <c>owners</c> collection (almost always <c>User</c>, occasionally
    /// a <c>servicePrincipal</c> owning another object) down to <see cref="EntraOwnerSummary"/>,
    /// using <paramref name="resolvedOwners"/> (see <see cref="ResolveOwnerDetailsAsync"/>) for
    /// display name/mail — the raw <paramref name="owners"/> collection only ever carries an id.
    /// <c>DisplayName</c> is defined per-subtype (not on the base <see cref="DirectoryObject"/>),
    /// and <c>Mail</c>/<c>UserPrincipalName</c> only exist on <see cref="User"/> — other owner
    /// types just get an id/display name. An owner id absent from <paramref name="resolvedOwners"/>
    /// (resolution failed, or the id was deleted from the tenant since) falls back to id-only.
    /// </summary>
    private static IReadOnlyList<EntraOwnerSummary> ToOwnerSummaries(
        IEnumerable<DirectoryObject>? owners, IReadOnlyDictionary<string, DirectoryObject> resolvedOwners)
    {
        if (owners is null)
        {
            return [];
        }

        return owners
            .Select(owner =>
            {
                var resolved = owner.Id is not null && resolvedOwners.TryGetValue(owner.Id, out var match) ? match : owner;

                return resolved switch
                {
                    User user => new EntraOwnerSummary(user.Id ?? string.Empty, user.DisplayName, user.Mail ?? user.UserPrincipalName),
                    ServicePrincipal sp => new EntraOwnerSummary(sp.Id ?? string.Empty, sp.DisplayName, null),
                    Group group => new EntraOwnerSummary(group.Id ?? string.Empty, group.DisplayName, null),
                    _ => new EntraOwnerSummary(resolved.Id ?? string.Empty, null, null)
                };
            })
            .ToArray();
    }

    private static EntraApplicationType ToApplicationType(ServicePrincipal servicePrincipal)
    {
        if (string.Equals(servicePrincipal.ServicePrincipalType, "ManagedIdentity", StringComparison.OrdinalIgnoreCase))
        {
            return EntraApplicationType.ManagedIdentity;
        }

        if (Guid.TryParse(servicePrincipal.AppOwnerOrganizationId?.ToString(), out var ownerOrganizationId) &&
            ownerOrganizationId == s_microsoftOwnerOrganizationId)
        {
            return EntraApplicationType.MicrosoftApplication;
        }

        return EntraApplicationType.EnterpriseApplication;
    }

    private static IReadOnlyList<EntraCredentialSummary> ToCredentialSummaries(IEnumerable<PasswordCredential>? credentials, EntraCredentialType type)
    {
        if (credentials is null)
        {
            return [];
        }

        return credentials
            .Select(c => new EntraCredentialSummary(c.KeyId?.ToString() ?? string.Empty, type, c.DisplayName, c.StartDateTime, c.EndDateTime))
            .ToArray();
    }

    private static IReadOnlyList<EntraCredentialSummary> ToCredentialSummaries(IEnumerable<KeyCredential>? credentials)
    {
        if (credentials is null)
        {
            return [];
        }

        return credentials
            .Select(c => new EntraCredentialSummary(c.KeyId?.ToString() ?? string.Empty, EntraCredentialType.Certificate, c.DisplayName, c.StartDateTime, c.EndDateTime))
            .ToArray();
    }
}
