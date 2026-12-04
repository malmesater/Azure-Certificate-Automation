using AutoCert.Entra;

using Azure.Core;
using Azure.Security.KeyVault.Certificates;
using Azure.Security.KeyVault.Secrets;

using Microsoft.Extensions.Logging;
using Microsoft.Graph;

namespace AutoCert.App.Services.Entra;

/// <summary>
/// <see cref="IEntraDirectoryService"/> implementation backed by the Microsoft Graph SDK,
/// authenticated as the bot's own managed identity.
/// </summary>
/// <remarks>
/// <para>
/// List operations (<see cref="GetAppRegistrationsAsync"/>/<see cref="GetEnterpriseApplicationsAsync"/>)
/// only require the tenant-wide read implied by <c>Application.ReadWrite.OwnedBy</c> (which,
/// like <c>Application.Read.All</c>, allows listing/reading every application and service
/// principal). Write operations (<see cref="EvaluateAndRotateAsync"/>) additionally require the
/// bot's identity to be an <c>Owner</c> of the specific object being rotated — Graph returns
/// <c>403 Forbidden</c> otherwise, which is surfaced as a failed <see cref="EntraCredentialRotationResult"/>.
/// </para>
/// <para>
/// Dedup logic for <see cref="GetEnterpriseApplicationsAsync"/>: a service principal is only
/// reported as an "Enterprise Application" when its <c>appId</c> does not match any application
/// object this tenant owns — see docs/setup/entra-id/installation.md and the class remarks on
/// <see cref="EntraCredentialKind"/> for why <c>appId</c>, not <c>id</c>, is the correct dedup key.
/// </para>
/// </remarks>
public sealed partial class GraphEntraDirectoryService : IEntraDirectoryService
{
    private static readonly string[] s_applicationSelect = ["id", "appId", "displayName", "passwordCredentials", "keyCredentials", "applicationTemplateId"];
    private static readonly string[] s_servicePrincipalSelect =
        ["id", "appId", "displayName", "passwordCredentials", "keyCredentials", "servicePrincipalType", "appOwnerOrganizationId", "applicationTemplateId"];
    // Microsoft Graph does not honor a nested $select on the owners navigation property of
    // applications/servicePrincipals — however this is written, Graph only ever returns each
    // owner's id, silently dropping displayName/mail/userPrincipalName. Resolving those requires
    // a separate directoryObjects/getByIds batch call — see ResolveOwnerDetailsAsync.
    private static readonly string[] s_ownersExpand = ["owners($select=id)"];

    /// <summary>
    /// <c>applicationTemplateId</c> of the "On-premises application" gallery template — the
    /// template Microsoft Entra application proxy tutorials/scripts instantiate to publish a new
    /// on-premises app (see "Configure application proxy using Microsoft Graph APIs"). Used as the
    /// v1.0-compatible signal for <c>IsAppProxy</c> below: the authoritative property
    /// (<c>onPremisesPublishing</c>/<c>isOnPremPublishingEnabled</c>) only exists on Graph's
    /// <c>beta</c> endpoint, which this bot's stable <c>Microsoft.Graph</c> v1.0 client can't read.
    /// This deliberately only catches apps created from the generic "On-premises application"
    /// template — gallery SaaS apps published through App Proxy via their own dedicated template
    /// (e.g. SAP, custom SAML apps) carry a different <c>applicationTemplateId</c> and won't be
    /// flagged; a future move to the beta endpoint would remove this limitation entirely.
    /// </summary>
    private static readonly Guid s_appProxyApplicationTemplateId = Guid.Parse("8adf8e6e-67b2-4cf2-a259-e3dc5476c621");

    /// <summary>
    /// Microsoft's own home tenant id — service principals whose <c>appOwnerOrganizationId</c>
    /// matches this are first-party Microsoft applications ("Microsoft Applications" in the Entra
    /// ID portal's Enterprise applications filter), as opposed to third-party/multi-tenant
    /// "Enterprise Applications".
    /// </summary>
    private static readonly Guid s_microsoftOwnerOrganizationId = Guid.Parse("f8cdef31-a31e-4b4a-93e4-5f571e91255a");

    /// <summary>
    /// How long after a credential's own expiry to wait before removing it from Graph — gives a
    /// grace period in case something is still (mis)using the expired value at the exact moment
    /// it lapses. Deliberately not per-target configurable, unlike <see cref="EntraCredentialTarget.RotateWithinDays"/>.
    /// </summary>
    private const int RemovalGraceDays = 10;

    /// <summary>Microsoft Graph's own per-call limit on <c>directoryObjects/getByIds</c>.</summary>
    private const int GetByIdsBatchSize = 1000;

    private readonly GraphServiceClient _graphClient;
    private readonly GraphServiceClient _listGraphClient;
    private readonly EntraSubTenantGraphClient _subTenantClient;
    private readonly TokenCredential _credential;
    private readonly CertificateClient _certificateClient;
    private readonly SecretClient _secretClient;
    private readonly Microsoft.Graph.Beta.GraphServiceClient _betaGraphClient;
    private readonly Microsoft.Graph.Beta.GraphServiceClient? _subTenantBetaGraphClient;
    private readonly ILogger<GraphEntraDirectoryService> _logger;
    private string? _cachedBotObjectId;
    private string? _cachedSubTenantObjectId;

    public GraphEntraDirectoryService(
        GraphServiceClient graphClient,
        EntraReaderGraphClient readerGraphClient,
        EntraSubTenantGraphClient subTenantClient,
        TokenCredential credential,
        CertificateClient certificateClient,
        SecretClient secretClient,
        ILogger<GraphEntraDirectoryService> logger)
    {
        ArgumentNullException.ThrowIfNull(graphClient);
        ArgumentNullException.ThrowIfNull(readerGraphClient);
        ArgumentNullException.ThrowIfNull(subTenantClient);
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentNullException.ThrowIfNull(certificateClient);
        ArgumentNullException.ThrowIfNull(secretClient);
        ArgumentNullException.ThrowIfNull(logger);

        _graphClient = graphClient;
        // Tenant-wide listing (GetAllApplicationsAsync/GetAllServicePrincipalsAsync) uses the
        // reader app's client when one is configured, so those calls work even before
        // Application.ReadWrite.OwnedBy is admin-consented on the bot's own identity — see
        // EntraReaderGraphClient. Write operations (AddPassword/RemovePassword/PATCH keyCredentials) and
        // ResolveBotObjectIdAsync always use the bot's own identity below, regardless.
        _listGraphClient = readerGraphClient.Client ?? graphClient;
        _subTenantClient = subTenantClient;
        _credential = credential;
        _certificateClient = certificateClient;
        _secretClient = secretClient;
        // App Proxy's custom-domain certificate (onPremisesPublishing) only exists on Graph's
        // beta endpoint — there is no v1.0 equivalent. Built from the same TokenCredential(s) as
        // the v1.0 clients above (no separate app registration/consent needed:
        // Application.ReadWrite.OwnedBy already covers writing onPremisesPublishing).
        _betaGraphClient = new Microsoft.Graph.Beta.GraphServiceClient(credential, ["https://graph.microsoft.com/.default"]);
        _subTenantBetaGraphClient = subTenantClient.Credential is { } subTenantCredential
            ? new Microsoft.Graph.Beta.GraphServiceClient(subTenantCredential, ["https://graph.microsoft.com/.default"])
            : null;
        _logger = logger;
    }

    /// <summary>
    /// Resolves which <see cref="GraphServiceClient"/> should perform writes (AddPassword/RemovePassword/
    /// PATCH keyCredentials) for <paramref name="target"/> — the bot's own identity for home-tenant
    /// targets, or the configured sub-tenant app for <see cref="EntraCredentialTarget.IsSubTenant"/> ones.
    /// </summary>
    private GraphServiceClient GetWriteClient(EntraCredentialTarget target)
    {
        if (!target.IsSubTenant)
        {
            return _graphClient;
        }

        return _subTenantClient.Client
            ?? throw new InvalidOperationException(
                "This registration targets the configured sub-tenant, but no sub-tenant app is configured (or its Key Vault client secret hasn't been provisioned yet). See docs/setup/entra-id/installation.md.");
    }

    /// <summary>Beta-endpoint counterpart to <see cref="GetWriteClient"/>, used only by App Proxy certificate operations.</summary>
    private Microsoft.Graph.Beta.GraphServiceClient GetBetaWriteClient(EntraCredentialTarget target)
    {
        if (!target.IsSubTenant)
        {
            return _betaGraphClient;
        }

        return _subTenantBetaGraphClient
            ?? throw new InvalidOperationException(
                "This registration targets the configured sub-tenant, but no sub-tenant app is configured (or its Key Vault client secret hasn't been provisioned yet). See docs/setup/entra-id/installation.md.");
    }
}
