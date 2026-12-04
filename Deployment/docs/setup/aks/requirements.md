# Azure Kubernetes Service (AKS) — Requirements

One-time, manual prerequisites on the cluster itself — things this deployment cannot automate, the
same way it can't enable a managed identity on an Application Gateway or API Management service.
Complete this page **before** registering the cluster on the web UI's Automation page.

This is the mirror image of [`access.md`](access.md): `access.md` covers what the **bot's**
identity needs (which this deployment largely automates via `Deployment/settings/*.json`); this
page covers what the **cluster itself** needs, which it never can.

## 1. Managed Microsoft Entra ID integration + Azure RBAC for Kubernetes Authorization

```powershell
az aks update --resource-group <rg> --name <cluster-name> --enable-aad --enable-azure-rbac
```

Or, for a new cluster:

```powershell
az aks create --resource-group <rg> --name <cluster-name> --enable-aad --enable-azure-rbac --generate-ssh-keys
```

Verify:

```powershell
az aks show --resource-group <rg> --name <cluster-name> --query "aadProfile.{managed:managed,azureRbac:enableAzureRbac}" -o table
```

Both must be `true`. This bot authenticates to the Kubernetes API as its own Microsoft Entra
identity and relies entirely on Azure RBAC (not Kubernetes-native RBAC) to authorize it — see
[`access.md`](access.md).

## 2. Secrets Store CSI Driver + Azure Key Vault provider

```powershell
az aks enable-addons --resource-group <rg> --name <cluster-name> --addons azure-keyvault-secrets-provider
```

Enable the rotation reconciler too (so renewed certificates are actually picked up without a pod
restart) — check whether it's already on:

```powershell
az aks show --resource-group <rg> --name <cluster-name> --query "addonProfiles.azureKeyvaultSecretsProvider.config.enableSecretRotation" -o tsv
```

If not `true`:

```powershell
az aks update --resource-group <rg> --name <cluster-name> --enable-secret-rotation --rotation-poll-interval 2m
```

## 3. An Azure Workload Identity, federated with a ServiceAccount in the target namespace

The `SecretProviderClass` this bot manages reads Key Vault using an
[Azure Workload Identity](https://learn.microsoft.com/azure/aks/workload-identity-overview) — not
the bot's own identity, and not a Pod Identity (retired). One-time setup:

```powershell
# Create (or reuse) a user-assigned managed identity
az identity create --resource-group <rg> --name id-example-com-tls

$clientId = az identity show --resource-group <rg> --name id-example-com-tls --query clientId -o tsv
$oidcIssuer = az aks show --resource-group <rg> --name <cluster-name> --query oidcIssuerProfile.issuerUrl -o tsv

# Federate it with a ServiceAccount in the target namespace
az identity federated-credential create `
  --name example-com-tls-fic `
  --identity-name id-example-com-tls `
  --resource-group <rg> `
  --issuer $oidcIssuer `
  --subject system:serviceaccount:<namespace>:<service-account-name> `
  --audience api://AzureADTokenExchange

# Create the ServiceAccount itself, annotated with the identity's client ID
kubectl create serviceaccount <service-account-name> --namespace <namespace>
kubectl annotate serviceaccount <service-account-name> --namespace <namespace> azure.workload.identity/client-id=$clientId
```

Note `$clientId` — this is what you register as the target's **workload identity client ID**
parameter.

The identity also needs **Key Vault Secrets User** on the certificate's Key Vault. **The
deployment can grant this for you:** set `identityName` (here `id-example-com-tls`) on the cluster's
entry in `aks.settings.json`, plus `keyVaults` for a vault dedicated to it. See
[`access.md`](access.md#auto-configure-add-to-deployment) and
[Target → Key Vault Access](../key-vault-access.md).

Once these are in place, continue to [`access.md`](access.md) to grant the bot the roles it needs.

## See Also

- [Setup Guide](README.md) — how AKS distribution works
- [Setup Guides Index](../README.md) — all distribution targets
