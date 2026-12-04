# Azure Kubernetes Service (AKS) — Setup Guide

Push renewed certificates into an AKS cluster via the [Azure Key Vault Provider for Secrets Store
CSI Driver](https://azure.github.io/secrets-store-csi-driver-provider-azure/), so an Ingress can
serve TLS from a Kubernetes `Secret` that's always kept in sync with Key Vault.

**Distribution target type:** `azure.aks`
**Transport:** Kubernetes API (authenticated via Microsoft Entra ID), plus one Azure Resource
Manager call to read the cluster's connection details
**Auto-bind:** N/A — there is no DNS/hostname concept at this layer; Ingress routing is entirely
your own Kubernetes configuration

## Why This One's Different

Every other distribution target in this bot is a single ARM resource this bot pushes a certificate
into directly. AKS is different in two ways:

1. **This bot never touches TLS private key material, and never writes the Kubernetes `Secret`
   itself.** The Secrets Store CSI Driver — already running in-cluster, under its own identity —
   reads the certificate straight from Key Vault and syncs it into a native `Secret` on its own
   schedule. This bot's only job is to keep a `SecretProviderClass` custom resource pointed at the
   right Key Vault certificate object; a declarative "keep this link correct" step, not a push.
2. **Authorization isn't ARM RBAC — it's Kubernetes API authorization**, brokered through Microsoft
   Entra ID. This needs its own, materially different setup from every other target — see
   [Requirements](requirements.md) and [`access.md`](access.md).

## How It Works

```
1. Certificate renewed
   ↓
2. Bot reads the AKS cluster's own API server address + CA certificate
   (one ARM call — the returned kubeconfig's exec/kubelogin section is discarded)
   ↓
3. Bot authenticates to the Kubernetes API directly with its own Microsoft Entra token
   (Azure RBAC for Kubernetes Authorization, not a Kubernetes ServiceAccount token)
   ↓
4. Compares the desired SecretProviderClass spec against what's already on the cluster
   - Already correct? Skip entirely — no Kubernetes API write at all.
   ↓
5. Otherwise: creates/updates the SecretProviderClass
   ↓
6. The CSI driver's own rotation reconciler (NOT this bot) notices the change and re-syncs
   the certificate into the Kubernetes Secret on its own poll interval
```

The certificate is read from Key Vault as `objectType: secret` (not `cert`) with
`objectFormat: pem` — the same "read the full bundle including the private key" trick every
`pfx`-source distributor elsewhere in this project already uses via `SecretClient`, needed because
Key Vault's certificate endpoint alone never returns the private key.

## ⚠️ Preview feature involved

Authorizing this bot's writes to the `SecretProviderClass` custom resource uses a **custom Azure
role combined with an Azure ABAC condition** — Microsoft currently documents ABAC conditions for
AKS as a **preview** feature (see
[Microsoft's docs](https://learn.microsoft.com/azure/aks/entra-id-authorization)). This is the
narrowest mechanism available today (built-in AKS roles don't cover custom resources at all — see
[`access.md`](access.md)), but a preview feature can still change before general availability.
**This target type has not yet been validated against a real cluster** — re-verify the whole
authorization path once you have one to test against.

## In This Guide

- [Requirements](requirements.md) — one-time prerequisites on the cluster itself
- [`access.md`](access.md) — RBAC roles and how to grant them
- [`configuration.md`](configuration.md) — registering the target in the web UI, and verifying it worked
- [`troubleshooting.md`](troubleshooting.md) — common issues

## See Also

- [Distribution Engine](../../../../Development/docs/applications/distribution-engine.md) — how distribution works across all targets
- [Setup Guides Index](../README.md) — all distribution targets
