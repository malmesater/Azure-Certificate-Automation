using System.Net;
using System.Text.Json;

using Azure.Core;
using Azure.ResourceManager.ContainerService;

using k8s;
using k8s.Autorest;

namespace AutoCert.Distribution;

public sealed partial class AzureKubernetesDistributor
{
    /// <inheritdoc />
    public async Task<DistributionResult> DistributeAsync(DistributionContext context, DistributionTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(target);

        var startedAt = DateTimeOffset.UtcNow;
        var subscriptionId = AzureAppServiceDistributor.ResolveSubscriptionId(target.SubscriptionId, options.Value.SelfResourceId);
        var kubernetesNamespace = target.Parameters[NamespaceParameter];
        var secretProviderClassName = target.Parameters[SecretProviderClassNameParameter];
        var secretName = target.Parameters[SecretNameParameter];
        var identityClientId = target.Parameters[IdentityClientIdParameter];

        var clusterResourceId = new ResourceIdentifier($"/subscriptions/{subscriptionId}/resourceGroups/{target.ResourceGroup}/providers/Microsoft.ContainerService/managedClusters/{target.ResourceName}");
        ContainerServiceManagedClusterResource cluster;
        ContainerServiceManagedClusterData clusterData;

        try
        {
            cluster = armClient.GetContainerServiceManagedClusterResource(clusterResourceId);
            clusterData = (await cluster.GetAsync(cancellationToken).ConfigureAwait(false)).Value.Data;
        }
        catch (Exception ex)
        {
            LogClusterFetchFailed(logger, target.Id, target.ResourceName, ex.Message);
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Failed to fetch AKS cluster '{target.ResourceName}' in resource group '{target.ResourceGroup}': {ex.Message}");
        }

        var aadProfile = clusterData.AadProfile;

        if (aadProfile is not { IsManagedAadEnabled: true } || aadProfile.TenantId is null)
        {
            return DistributionResult.Failure(
                target,
                startedAt,
                $"AKS cluster '{target.ResourceName}' does not have managed Microsoft Entra ID integration enabled — required before Azure RBAC for Kubernetes Authorization (and this distributor) can work. See docs/setup/aks/installation.md.");
        }

        if (aadProfile.IsAzureRbacEnabled is not true)
        {
            return DistributionResult.Failure(
                target,
                startedAt,
                $"AKS cluster '{target.ResourceName}' has Microsoft Entra ID integration enabled but not Azure RBAC for Kubernetes Authorization (`--enable-azure-rbac`) — this distributor authenticates as the bot's own identity and relies entirely on Azure RBAC (with an ABAC condition) to authorize it, not Kubernetes-native RBAC.");
        }

        IKubernetes kubernetesClient;

        try
        {
            kubernetesClient = await BuildKubernetesClientAsync(cluster, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogClientBuildFailed(logger, target.Id, target.ResourceName, ex.Message);
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Failed to establish a Kubernetes API connection to AKS cluster '{target.ResourceName}': {ex.Message}");
        }

        // CustomObjectsOperationsExtensions targets ICustomObjectsOperations, which Kubernetes
        // implements explicitly (not exposed directly on the IKubernetes façade interface).
        var customObjects = (ICustomObjectsOperations)kubernetesClient;

        var manifest = BuildManifest(kubernetesNamespace, secretProviderClassName, secretName, identityClientId, aadProfile.TenantId.Value, context);
        using var desiredDocument = JsonSerializer.SerializeToDocument(manifest, s_jsonOptions);
        var desiredSpec = desiredDocument.RootElement.GetProperty("spec");

        object? existing = null;

        try
        {
            existing = await customObjects.GetNamespacedCustomObjectAsync(
                SecretProviderClassGroup, SecretProviderClassVersion, kubernetesNamespace, SecretProviderClassPlural, secretProviderClassName, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (HttpOperationException ex) when (ex.Response.StatusCode == HttpStatusCode.NotFound)
        {
            // Doesn't exist yet — falls through to a create below.
        }
        catch (Exception ex)
        {
            LogSecretProviderClassFetchFailed(logger, target.Id, secretProviderClassName, ex.Message);
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Failed to check the existing SecretProviderClass '{secretProviderClassName}' in namespace '{kubernetesNamespace}': {ex.Message}");
        }

        string? existingResourceVersion = null;

        if (existing is not null)
        {
            using var existingDocument = JsonSerializer.SerializeToDocument(existing, s_jsonOptions);

            if (existingDocument.RootElement.TryGetProperty("metadata", out var existingMetadata))
            {
                existingResourceVersion = existingMetadata.TryGetProperty("resourceVersion", out var resourceVersionElement)
                    ? resourceVersionElement.GetString()
                    : null;
            }

            if (existingDocument.RootElement.TryGetProperty("spec", out var existingSpec) && JsonElement.DeepEquals(existingSpec, desiredSpec))
            {
                return DistributionResult.Skip(target, startedAt, $"SecretProviderClass '{secretProviderClassName}' already references the current Key Vault certificate object — no update needed. The Secrets Store CSI Driver's own rotation reconciler (not this bot) is what actually delivers the renewed certificate into the cluster.");
            }
        }

        var steps = new List<DistributionStep>();

        try
        {
            if (existing is null)
            {
                await customObjects.CreateNamespacedCustomObjectAsync(
                    manifest, SecretProviderClassGroup, SecretProviderClassVersion, kubernetesNamespace, SecretProviderClassPlural, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                steps.Add(new DistributionStep("create-secretproviderclass", DistributionOutcome.Succeeded, $"Created SecretProviderClass '{secretProviderClassName}' in namespace '{kubernetesNamespace}'."));
            }
            else
            {
                manifest.Metadata.ResourceVersion = existingResourceVersion;

                await customObjects.ReplaceNamespacedCustomObjectAsync(
                    manifest, SecretProviderClassGroup, SecretProviderClassVersion, kubernetesNamespace, SecretProviderClassPlural, secretProviderClassName, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                steps.Add(new DistributionStep("update-secretproviderclass", DistributionOutcome.Succeeded, $"Updated SecretProviderClass '{secretProviderClassName}' in namespace '{kubernetesNamespace}'."));
            }
        }
        catch (Exception ex)
        {
            LogSecretProviderClassWriteFailed(logger, target.Id, secretProviderClassName, ex.Message);
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Failed to write SecretProviderClass '{secretProviderClassName}' in namespace '{kubernetesNamespace}': {ex.Message}",
                steps);
        }

        LogDistributed(logger, target.Id, target.ResourceName, secretProviderClassName, kubernetesNamespace);
        return DistributionResult.Success(target, startedAt, steps);
    }
}
