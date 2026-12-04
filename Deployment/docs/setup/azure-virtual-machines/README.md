# Native Azure Virtual Machines — Setup Guide

Deploy certificates to native Azure Virtual Machines (not Arc-connected) running Linux (Nginx/Apache2)
or Windows (IIS/Apache2/Remote Desktop Gateway). Any combination of services on one machine is a single target; none at all
is also valid, and means the certificate is kept up to date with no web server reloaded.

**Distribution target types:** `azure.vm.linux`, `azure.vm.windows`
**Transport:** the Azure Key Vault VM extension (certificate delivery, both OSes) plus
`Microsoft.Compute/virtualMachines/runCommand` (a small follow-up script — Linux always, to reload
the web server; Windows once per configured service, to rebind IIS or to write Apache PEM files and
restart it)
**Auto-bind:** No — manual vhost/IIS binding configuration

## How It Works

Both OSes follow the same pattern as [Arc-enabled
machines](../azure-arc-machines/README.md#how-it-works). The key difference from Arc is the ARM
resource type: native Azure VMs use `Microsoft.Compute/virtualMachines` instead of Arc's
`Microsoft.HybridCompute/machines` — and, for Linux, the extension's `authenticationSettings` is
omitted (optional for a system-assigned identity on a native VM; required for Arc).

Like Arc machines, the certificate is never transmitted through Azure's control plane — the Key
Vault VM extension talks to Key Vault directly using the machine's own identity on both OSes.

```
Linux:
1. Bot ensures the Key Vault VM extension (KeyVaultForLinux) is installed and observes
   this certificate, with an ACL granting the configured serviceUser read access to the
   private key, bumping its forceUpdateTag so it re-syncs promptly
2. Extension delivers the certificate under
   /var/lib/waagent/Microsoft.Azure.KeyVault.Store/ as a stable symlink, on its own
3. Bot triggers Run Command to run a small reload-only script that waits for the
   symlink to reflect the expected thumbprint, then reloads Nginx/Apache2

Windows:
1. Bot ensures the Key Vault VM extension is installed and observes this certificate,
   bumping its forceUpdateTag so it re-syncs promptly
2. Extension delivers the certificate into Cert:\LocalMachine\My on its own
3. For each configured service, the bot triggers Run Command: IIS gets a binding-only
   script that waits for the certificate to land and rebinds the site; Apache gets one that
   fetches the certificate from Key Vault itself (the extension imports the key as
   non-exportable, and mod_ssl needs PEM), writes fullchain.pem/privkey.pem and restarts
```

This two-direction RBAC model (bot triggers/installs, machine reads) keeps permissions narrowly
scoped — the bot never touches the certificate directly on the machine.

## Differences from Arc Machines

| Aspect | Arc Machines | Native VMs |
| --- | --- | --- |
| **Connection method** | Azure Arc for hybrid servers | Native Azure VM API |
| **Supported OS** | Linux or Windows | Linux or Windows |
| **Trigger API** | RunCommand (Arc) | Run Command (VM) |
| **Setup complexity** | Arc-enable required | Managed identity required |
| **Best for** | Hybrid/on-premises servers connected to Azure | Native Azure VMs |

## In This Guide

- [Requirements](requirements.md) — one-time prerequisites on the VM
- [`access.md`](access.md) — RBAC roles and how to grant them
- [`configuration.md`](configuration.md) — registering the target in the web UI, and verifying it worked
- [`troubleshooting.md`](troubleshooting.md) — common issues

## See Also

- [Arc-Enabled Machines](../azure-arc-machines/README.md) — same mechanics, hybrid/on-premises machines
- [Distribution Engine](../../../../Development/docs/applications/distribution-engine.md) — how distribution works across all targets
- [Setup Guides Index](../README.md) — all distribution targets
