# AKS — Configuration

## Setup in Web UI

1. Open the web UI → **Automation** page
2. Click **+ Add Target**
3. **Certificate:** select the certificate
4. **Target type:** select **Azure Kubernetes Service (AKS)**
5. **AKS cluster name:** pick it from the list. It only shows resources this bot has been granted
   access to, across every subscription it can see.
6. **Not in the list?** Click **Enter manually** and type the subscription ID (blank = the bot's
   own subscription), resource group and name. A missing resource usually means the bot has no
   role on it yet; see [Access](access.md).
7. **Kubernetes namespace:** where the `SecretProviderClass` (and its synced `Secret`) live
8. **SecretProviderClass name:** any free-form name — created automatically, no need to create it
   on the cluster yourself first
9. **Kubernetes Secret name:** the CSI driver syncs the certificate into a `Secret` of this name —
   point your Ingress's `tls.secretName` at it
10. **Workload identity client ID:** the Azure Workload Identity's client ID from
    [Requirements](requirements.md)'s federated-credential step
11. Click **Save**

## Verify Setup

```bash
kubectl get secretproviderclass <name> --namespace <namespace> -o yaml
kubectl get secret <secret-name> --namespace <namespace>
```

The `SecretProviderClass` should exist with the expected `keyvaultName`/`objects`/`secretObjects`.
The `Secret` won't exist until the CSI driver actually syncs it — that happens once a pod mounts
the corresponding volume (or immediately, if the rotation reconciler is enabled and already ran).
Check driver logs if it never appears:

```bash
kubectl logs -n kube-system -l app=secrets-store-csi-driver --tail=100
```

## See Also

- [`access.md`](access.md) — RBAC required before this step will succeed
- [`troubleshooting.md`](troubleshooting.md) — if distribution fails
