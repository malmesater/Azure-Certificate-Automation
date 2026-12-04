using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Serialization;

using Azure.Core;
using Azure.ResourceManager.ContainerService;
using Azure.ResourceManager.ContainerService.Models;

using k8s;

namespace AutoCert.Distribution;

public sealed partial class AzureKubernetesDistributor
{
    /// <summary>
    /// Builds a Kubernetes API client authenticated as the bot's own identity, bypassing the
    /// <c>exec</c>/<c>kubelogin</c> credential plugin the cluster's own returned kubeconfig
    /// specifies — only that kubeconfig's server FQDN and CA certificate are used; a fresh
    /// Microsoft Entra token for the AKS server application is presented as the bearer token
    /// instead. See this class's remarks for why.
    /// </summary>
    private async Task<IKubernetes> BuildKubernetesClientAsync(ContainerServiceManagedClusterResource cluster, CancellationToken cancellationToken)
    {
        var credentials = await cluster.GetClusterUserCredentialsAsync(serverFqdn: null, format: KubeConfigFormat.Azure, cancellationToken).ConfigureAwait(false);
        var kubeconfigBytes = credentials.Value.Kubeconfigs.FirstOrDefault()?.Value
            ?? throw new InvalidOperationException("AKS returned no kubeconfig from ListClusterUserCredential.");

        using var kubeconfigStream = new MemoryStream(kubeconfigBytes);
        var parsedConfig = await KubernetesClientConfiguration.LoadKubeConfigAsync(kubeconfigStream).ConfigureAwait(false);
        var clusterEndpoint = parsedConfig.Clusters?.FirstOrDefault()?.ClusterEndpoint
            ?? throw new InvalidOperationException("The kubeconfig returned by AKS has no cluster entry.");

        if (string.IsNullOrWhiteSpace(clusterEndpoint.CertificateAuthorityData))
        {
            throw new InvalidOperationException("The kubeconfig returned by AKS has no embedded certificate-authority-data.");
        }

        var accessToken = await tokenCredential.GetTokenAsync(new TokenRequestContext([AksServerApplicationScope]), cancellationToken).ConfigureAwait(false);

        var configuration = new KubernetesClientConfiguration
        {
            Host = clusterEndpoint.Server,
            SslCaCerts = [X509CertificateLoader.LoadCertificate(Convert.FromBase64String(clusterEndpoint.CertificateAuthorityData))],
            AccessToken = accessToken.Token
        };

        return new Kubernetes(configuration);
    }

    /// <summary>Builds the desired <c>SecretProviderClass</c> spec — see this class's remarks for why each field is shaped the way it is.</summary>
    private static SecretProviderClassManifest BuildManifest(string kubernetesNamespace, string secretProviderClassName, string secretName, string identityClientId, Guid tenantId, DistributionContext context)
        => new()
        {
            Metadata = new SecretProviderClassMetadata
            {
                Name = secretProviderClassName,
                Namespace = kubernetesNamespace
            },
            Spec = new SecretProviderClassSpec
            {
                Parameters = new Dictionary<string, string>
                {
                    ["usePodIdentity"] = "false",
                    ["clientID"] = identityClientId,
                    ["keyvaultName"] = context.KeyVaultUri.Host.Split('.')[0],
                    ["tenantId"] = tenantId.ToString(),
                    ["objects"] = $"array:\n  - |\n    objectName: {context.CertificateName}\n    objectType: secret\n    objectFormat: pem\n"
                },
                SecretObjects =
                [
                    new SecretProviderClassSecretObject
                    {
                        SecretName = secretName,
                        Data =
                        [
                            new SecretProviderClassSecretData { ObjectName = context.CertificateName, Key = "tls.key" },
                            new SecretProviderClassSecretData { ObjectName = context.CertificateName, Key = "tls.crt" }
                        ]
                    }
                ]
            }
        };

    private sealed class SecretProviderClassManifest
    {
        [JsonPropertyName("apiVersion")]
        public string ApiVersion { get; init; } = $"{SecretProviderClassGroup}/{SecretProviderClassVersion}";

        [JsonPropertyName("kind")]
        public string Kind { get; init; } = "SecretProviderClass";

        [JsonPropertyName("metadata")]
        public required SecretProviderClassMetadata Metadata { get; init; }

        [JsonPropertyName("spec")]
        public required SecretProviderClassSpec Spec { get; init; }
    }

    private sealed class SecretProviderClassMetadata
    {
        [JsonPropertyName("name")]
        public required string Name { get; init; }

        [JsonPropertyName("namespace")]
        public required string Namespace { get; init; }

        /// <summary>Only set (and only serialized) when replacing an existing object — Kubernetes' optimistic-concurrency requirement for a PUT.</summary>
        [JsonPropertyName("resourceVersion")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ResourceVersion { get; set; }
    }

    private sealed class SecretProviderClassSpec
    {
        [JsonPropertyName("provider")]
        public string Provider { get; init; } = "azure";

        [JsonPropertyName("parameters")]
        public required Dictionary<string, string> Parameters { get; init; }

        [JsonPropertyName("secretObjects")]
        public required IReadOnlyList<SecretProviderClassSecretObject> SecretObjects { get; init; }
    }

    private sealed class SecretProviderClassSecretObject
    {
        [JsonPropertyName("secretName")]
        public required string SecretName { get; init; }

        [JsonPropertyName("type")]
        public string Type { get; init; } = "kubernetes.io/tls";

        [JsonPropertyName("data")]
        public required IReadOnlyList<SecretProviderClassSecretData> Data { get; init; }
    }

    private sealed class SecretProviderClassSecretData
    {
        [JsonPropertyName("objectName")]
        public required string ObjectName { get; init; }

        [JsonPropertyName("key")]
        public required string Key { get; init; }
    }
}
