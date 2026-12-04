# AKS — Troubleshooting

| Issue | Solution |
| --- | --- |
| **"does not have managed Microsoft Entra ID integration enabled"** | Run `az aks update --enable-aad --enable-azure-rbac` — see [Requirements](requirements.md) |
| **"has Microsoft Entra ID integration enabled but not Azure RBAC"** | Run `az aks update --enable-azure-rbac` — managed AAD alone isn't enough, this bot relies entirely on Azure RBAC for Kubernetes Authorization |
| **"Failed to establish a Kubernetes API connection"** | Confirm the bot's identity has "Azure Kubernetes Service Cluster User Role" on the cluster — see [`access.md`](access.md) |
| **403 Forbidden writing the SecretProviderClass** | Confirm the custom role + ABAC condition assignment exists and has propagated (can take up to 5 minutes) — see [`access.md`](access.md). Double check the condition text matches exactly; a typo silently blocks everything instead of erroring clearly |
| **SecretProviderClass created, but the Kubernetes Secret never appears** | The CSI driver only syncs `secretObjects` into a real `Secret` once a pod mounts the corresponding CSI volume, unless the rotation reconciler is enabled — see [Requirements](requirements.md)'s step 2. Check `kubectl logs -n kube-system -l app=secrets-store-csi-driver` |
| **Secret exists but Ingress still serves the old certificate** | Depends on your Ingress controller — some (e.g. NGINX) need the pod to notice the Secret changed; this is entirely outside this bot's control once the CSI driver has synced it |
| **"AKS returned no kubeconfig from ListClusterUserCredential"** | Unexpected — file an issue; this should always return at least one entry for an AAD-enabled cluster |
| **Everything succeeds but the certificate never rotates on the cluster** | Confirm `enableSecretRotation` is `true` on the Key Vault CSI provider add-on — a `SecretProviderClass` alone does not enable auto-rotation |

## See Also

- [Setup Guides Index](../README.md) — general troubleshooting for permissions issues
- [Troubleshooting](../../troubleshooting/README.md) — repo-wide troubleshooting guide
