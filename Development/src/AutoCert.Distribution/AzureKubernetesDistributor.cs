using System.Text.Json;

using Azure.Core;
using Azure.ResourceManager;


using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCert.Distribution;

/// <summary>
/// Pushes a renewed certificate to an Azure Kubernetes Service (AKS) ingress via the
/// <see href="https://azure.github.io/secrets-store-csi-driver-provider-azure/">Azure Key Vault
/// Provider for Secrets Store CSI Driver</see>. Handles <see cref="WellKnownTargetTypes.AzureAks"/>
/// targets.
/// </summary>
/// <remarks>
/// <para>
/// <b>Unlike every other distributor here, this one never touches TLS private key material, and
/// never talks to the cluster's data plane for anything beyond one declarative object.</b> The CSI
/// driver — already running in-cluster with its own identity — reads the certificate from Key
/// Vault and syncs it into a native Kubernetes <c>Secret</c> (referenced by an Ingress's
/// <c>tls.secretName</c>) entirely on its own schedule (its <c>rotationPollInterval</c>, when the
/// rotation reconciler is enabled). This distributor's only job is to ensure a
/// <c>SecretProviderClass</c> custom resource exists with the right Key Vault
/// object/identity/format wired up — a declarative "keep this link correct" step, exactly the
/// same philosophy as <see cref="AzureApiManagementDistributor"/>'s and
/// <see cref="AzureContainerAppsDistributor"/>'s <c>keyVaultReference</c> source (do the ARM/K8s
/// write once, then let the target's own native sync mechanism handle propagation) — except here
/// there is no <c>pfx</c> fallback at all, since embedding a private key into a distributor this
/// bot runs would defeat the entire point of letting the CSI driver hold that material instead.
/// </para>
/// <para>
/// <b>Authentication to the Kubernetes API.</b> The AKS cluster must have managed Microsoft Entra
/// integration <i>and</i> Azure RBAC for Kubernetes Authorization enabled (<c>--enable-aad
/// --enable-azure-rbac</c>) — a manual, one-time cluster-side prerequisite this deployment cannot
/// automate (see <c>docs/setup/aks/installation.md</c>). Given that, this distributor authenticates
/// as the bot's own managed identity directly against the cluster's own API server: it resolves the
/// server's FQDN and CA certificate from <c>ManagedClusters_ListClusterUserCredentials</c> (an ARM
/// call — the returned kubeconfig's <c>exec</c>/<c>auth-provider</c> section, which would normally
/// invoke <c>kubelogin</c>, is deliberately ignored and discarded), then presents a fresh Microsoft
/// Entra access token for the AKS server application (the fixed, well-known application ID
/// <c>6dae42f8-4368-4678-94ff-3960e28e3630</c>) as a plain bearer token. This avoids depending on
/// the <c>kubelogin</c> binary or any interactive/device-code flow, which would not work from a
/// headless Function App.
/// </para>
/// <para>
/// <b>Authorization once authenticated.</b> Azure's built-in AKS roles (Reader/Writer/Admin) only
/// cover a curated allowlist of <i>built-in</i> Kubernetes resource types — none of them grant
/// access to a custom resource definition (CRD) like <c>SecretProviderClass</c>
/// (<c>secrets-store.csi.x-k8s.io/v1</c>), verified against Microsoft's own current documentation
/// while building this. The narrowest way to grant exactly this one CRD is a <i>custom</i> Azure
/// role (<c>Microsoft.ContainerService/managedClusters/customresources/read</c> and <c>/write</c>)
/// combined with an Azure ABAC condition restricting it to the
/// <c>secrets-store.csi.x-k8s.io</c>/<c>secretproviderclasses</c> group/kind — see
/// <c>deploy/bot/modules/aks_secretproviderclass_rbac.bicep</c>. Microsoft currently documents ABAC
/// conditions for AKS as a <b>preview</b> feature; re-verify this whole authorization path against
/// a real cluster once one is available (not yet live-validated — see the roadmap entry for this
/// phase) since a preview feature can still change before GA.
/// </para>
/// <para>
/// <b>The certificate itself is read via <c>objectType: secret</c>, not <c>objectType: cert</c>.</b>
/// Key Vault's certificate data-plane endpoint (<c>objectType: cert</c>) only returns the public
/// certificate — no private key — so it cannot back a TLS secret. Reading the same object by name
/// via the secret data-plane endpoint (<c>objectType: secret</c>) returns the full bundle including
/// the private key, exactly like every <c>pfx</c>-source distributor elsewhere in this project
/// already does via <c>SecretClient</c>. <c>objectFormat: pem</c> is required so the CSI driver can
/// split the bundle into the <c>tls.crt</c>/<c>tls.key</c> pair a Kubernetes TLS secret needs —
/// without it, the driver has a PFX blob it cannot split.
/// </para>
/// </remarks>
public sealed partial class AzureKubernetesDistributor(
    ArmClient armClient,
    TokenCredential tokenCredential,
    IOptions<AzureDistributorOptions> options,
    ILogger<AzureKubernetesDistributor> logger) : ICertificateDistributor
{
    private const string NamespaceParameter = "namespace";
    private const string SecretProviderClassNameParameter = "secretProviderClassName";
    private const string SecretNameParameter = "secretName";
    private const string IdentityClientIdParameter = "identityClientId";

    private const string SecretProviderClassGroup = "secrets-store.csi.x-k8s.io";
    private const string SecretProviderClassVersion = "v1";
    private const string SecretProviderClassPlural = "secretproviderclasses";

    /// <summary>
    /// Well-known, fixed Microsoft Entra application ID of the AKS API server — every AAD-enabled
    /// AKS cluster in every tenant shares this same server application ID; it is not
    /// cluster-specific and is not something this bot resolves dynamically.
    /// </summary>
    private const string AksServerApplicationScope = "6dae42f8-4368-4678-94ff-3960e28e3630/.default";

    private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);

    /// <inheritdoc />
    public bool CanHandle(DistributionTarget target)
        => target is not null
           && string.Equals(target.TargetType, WellKnownTargetTypes.AzureAks, StringComparison.OrdinalIgnoreCase)
           && !string.IsNullOrWhiteSpace(target.ResourceGroup)
           && !string.IsNullOrWhiteSpace(target.ResourceName)
           && target.Parameters.TryGetValue(NamespaceParameter, out var ns) && !string.IsNullOrWhiteSpace(ns)
           && target.Parameters.TryGetValue(SecretProviderClassNameParameter, out var spcName) && !string.IsNullOrWhiteSpace(spcName)
           && target.Parameters.TryGetValue(SecretNameParameter, out var secretName) && !string.IsNullOrWhiteSpace(secretName)
           && target.Parameters.TryGetValue(IdentityClientIdParameter, out var identityClientId) && !string.IsNullOrWhiteSpace(identityClientId);


    [LoggerMessage(LogLevel.Warning, "Failed to fetch AKS cluster '{ClusterName}'. TargetId: {TargetId}. Reason: {Reason}")]
    private static partial void LogClusterFetchFailed(ILogger logger, string targetId, string clusterName, string reason);

    [LoggerMessage(LogLevel.Warning, "Failed to establish a Kubernetes API connection to AKS cluster '{ClusterName}'. TargetId: {TargetId}. Reason: {Reason}")]
    private static partial void LogClientBuildFailed(ILogger logger, string targetId, string clusterName, string reason);

    [LoggerMessage(LogLevel.Warning, "Failed to fetch SecretProviderClass '{SecretProviderClassName}'. TargetId: {TargetId}. Reason: {Reason}")]
    private static partial void LogSecretProviderClassFetchFailed(ILogger logger, string targetId, string secretProviderClassName, string reason);

    [LoggerMessage(LogLevel.Warning, "Failed to write SecretProviderClass '{SecretProviderClassName}'. TargetId: {TargetId}. Reason: {Reason}")]
    private static partial void LogSecretProviderClassWriteFailed(ILogger logger, string targetId, string secretProviderClassName, string reason);

    [LoggerMessage(LogLevel.Information, "SecretProviderClass distributed to AKS. TargetId: {TargetId}. ClusterName: {ClusterName}. SecretProviderClassName: {SecretProviderClassName}. Namespace: {Namespace}")]
    private static partial void LogDistributed(ILogger logger, string targetId, string clusterName, string secretProviderClassName, string @namespace);
}
