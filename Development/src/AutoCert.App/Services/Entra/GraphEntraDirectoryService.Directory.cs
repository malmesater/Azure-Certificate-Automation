using AutoCert.Entra;

using Microsoft.Graph;
using Microsoft.Graph.Models;

namespace AutoCert.App.Services.Entra;

public sealed partial class GraphEntraDirectoryService
{
    public async Task<IReadOnlyList<EntraAppRegistrationSummary>> GetAppRegistrationsAsync(CancellationToken cancellationToken = default)
    {
        var botObjectId = await ResolveBotObjectIdAsync(cancellationToken).ConfigureAwait(false);
        var applications = await GetAllApplicationsAsync(_listGraphClient, includeOwners: true, cancellationToken).ConfigureAwait(false);
        var resolvedOwners = await ResolveOwnerDetailsAsync(
            _listGraphClient, applications.SelectMany(a => a.Owners ?? []).Select(o => o.Id).OfType<string>(), cancellationToken).ConfigureAwait(false);

        var results = applications
            .Select(app => new EntraAppRegistrationSummary(
                app.Id ?? string.Empty,
                app.AppId ?? string.Empty,
                app.DisplayName ?? string.Empty,
                IsOwnedByBot(app.Owners, botObjectId),
                IsAppProxyApplication(app.ApplicationTemplateId),
                ToCredentialSummaries(app.PasswordCredentials, EntraCredentialType.Secret),
                ToCredentialSummaries(app.KeyCredentials),
                Owners: ToOwnerSummaries(app.Owners, resolvedOwners)))
            .ToList();

        if (_subTenantClient.Client is { } subTenantClient)
        {
            var subTenantObjectId = await ResolveSubTenantObjectIdAsync(cancellationToken).ConfigureAwait(false);
            var subTenantApplications = await GetAllApplicationsAsync(subTenantClient, includeOwners: true, cancellationToken).ConfigureAwait(false);
            var subTenantResolvedOwners = await ResolveOwnerDetailsAsync(
                subTenantClient, subTenantApplications.SelectMany(a => a.Owners ?? []).Select(o => o.Id).OfType<string>(), cancellationToken).ConfigureAwait(false);

            results.AddRange(subTenantApplications.Select(app => new EntraAppRegistrationSummary(
                app.Id ?? string.Empty,
                app.AppId ?? string.Empty,
                app.DisplayName ?? string.Empty,
                IsOwnedByBot(app.Owners, subTenantObjectId),
                IsAppProxyApplication(app.ApplicationTemplateId),
                ToCredentialSummaries(app.PasswordCredentials, EntraCredentialType.Secret),
                ToCredentialSummaries(app.KeyCredentials),
                IsSubTenant: true,
                TenantName: _subTenantClient.DisplayName,
                Owners: ToOwnerSummaries(app.Owners, subTenantResolvedOwners))));
        }

        return results;
    }

    public async Task<IReadOnlyList<EntraEnterpriseApplicationSummary>> GetEnterpriseApplicationsAsync(CancellationToken cancellationToken = default)
    {
        var results = (await GetEnterpriseApplicationsForTenantAsync(
            _listGraphClient,
            ResolveBotObjectIdAsync,
            isSubTenant: false,
            tenantName: "This tenant",
            cancellationToken).ConfigureAwait(false)).ToList();

        if (_subTenantClient.Client is { } subTenantClient)
        {
            results.AddRange(await GetEnterpriseApplicationsForTenantAsync(
                subTenantClient,
                ResolveSubTenantObjectIdAsync,
                isSubTenant: true,
                tenantName: _subTenantClient.DisplayName,
                cancellationToken).ConfigureAwait(false));
        }

        return results;
    }

    /// <summary>
    /// Single-tenant worker behind <see cref="GetEnterpriseApplicationsAsync"/> — dedup is scoped
    /// per tenant (an appId owned in one tenant says nothing about a service principal in another).
    /// </summary>
    private async Task<IReadOnlyList<EntraEnterpriseApplicationSummary>> GetEnterpriseApplicationsForTenantAsync(
        GraphServiceClient client,
        Func<CancellationToken, Task<string?>> resolveOwnerObjectIdAsync,
        bool isSubTenant,
        string tenantName,
        CancellationToken cancellationToken)
    {
        var ownerObjectId = await resolveOwnerObjectIdAsync(cancellationToken).ConfigureAwait(false);

        // appId is the shared key between an application and its service principal (see
        // EntraCredentialKind remarks) — any service principal whose appId shows up here has a
        // local application object and therefore belongs on the App Registrations page instead.
        var owningApplications = await GetAllApplicationsAsync(client, includeOwners: false, cancellationToken).ConfigureAwait(false);
        var ownedAppIds = new HashSet<string>(owningApplications.Select(a => a.AppId).OfType<string>(), StringComparer.OrdinalIgnoreCase);

        var servicePrincipals = await GetAllServicePrincipalsAsync(client, cancellationToken).ConfigureAwait(false);
        var includedServicePrincipals = servicePrincipals
            .Where(sp => string.IsNullOrEmpty(sp.AppId) || !ownedAppIds.Contains(sp.AppId))
            .ToList();
        var resolvedOwners = await ResolveOwnerDetailsAsync(
            client, includedServicePrincipals.SelectMany(sp => sp.Owners ?? []).Select(o => o.Id).OfType<string>(), cancellationToken).ConfigureAwait(false);

        return includedServicePrincipals
            .Select(sp => new EntraEnterpriseApplicationSummary(
                sp.Id ?? string.Empty,
                sp.AppId ?? string.Empty,
                sp.DisplayName ?? string.Empty,
                IsOwnedByBot(sp.Owners, ownerObjectId),
                ToApplicationType(sp),
                IsAppProxyApplication(sp.ApplicationTemplateId),
                ToCredentialSummaries(sp.PasswordCredentials, EntraCredentialType.Secret),
                ToCredentialSummaries(sp.KeyCredentials),
                IsSubTenant: isSubTenant,
                TenantName: tenantName,
                Owners: ToOwnerSummaries(sp.Owners, resolvedOwners)))
            .ToArray();
    }

    private static async Task<IReadOnlyList<Application>> GetAllApplicationsAsync(GraphServiceClient client, bool includeOwners, CancellationToken cancellationToken)
    {
        var page = await client.Applications.GetAsync(config =>
        {
            config.QueryParameters.Select = includeOwners ? s_applicationSelect : ["id", "appId"];
            if (includeOwners)
            {
                config.QueryParameters.Expand = s_ownersExpand;
            }
            config.QueryParameters.Top = 999;
        }, cancellationToken).ConfigureAwait(false);

        var results = new List<Application>();

        if (page is not null)
        {
            var iterator = PageIterator<Application, ApplicationCollectionResponse>.CreatePageIterator(client, page, app =>
            {
                results.Add(app);
                return true;
            });
            await iterator.IterateAsync(cancellationToken).ConfigureAwait(false);
        }

        return results;
    }

    private static async Task<IReadOnlyList<ServicePrincipal>> GetAllServicePrincipalsAsync(GraphServiceClient client, CancellationToken cancellationToken)
    {
        var page = await client.ServicePrincipals.GetAsync(config =>
        {
            config.QueryParameters.Select = s_servicePrincipalSelect;
            config.QueryParameters.Expand = s_ownersExpand;
            config.QueryParameters.Top = 999;
        }, cancellationToken).ConfigureAwait(false);

        var results = new List<ServicePrincipal>();

        if (page is not null)
        {
            var iterator = PageIterator<ServicePrincipal, ServicePrincipalCollectionResponse>.CreatePageIterator(client, page, sp =>
            {
                results.Add(sp);
                return true;
            });
            await iterator.IterateAsync(cancellationToken).ConfigureAwait(false);
        }

        return results;
    }

    private static bool IsOwnedByBot(IEnumerable<DirectoryObject>? owners, string? botObjectId)
    {
        if (owners is null || string.IsNullOrEmpty(botObjectId))
        {
            return false;
        }

        return owners.Any(owner => string.Equals(owner.Id, botObjectId, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsAppProxyApplication(string? applicationTemplateId) =>
        Guid.TryParse(applicationTemplateId, out var templateId) && templateId == s_appProxyApplicationTemplateId;
}
