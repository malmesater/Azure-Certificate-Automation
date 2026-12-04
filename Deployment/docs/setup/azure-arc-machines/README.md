# Arc-Enabled Machines — Setup Guide

Deploy certificates to Azure Arc-enabled Linux (Nginx / Apache2) and Windows (IIS, optional)
machines.

**Distribution target types:** `arc.linux.nginx`, `arc.linux.apache2`, `arc.windows.iis`
**Transport:** the Azure Key Vault VM extension (certificate delivery, both OSes) plus
`Microsoft.HybridCompute/machines/runCommand` (a small follow-up script — Linux always, to reload
the web server; Windows only when an IIS site is configured, to rebind it)
**Auto-bind:** No — manual vhost/IIS binding configuration

## How It Works

### Linux (Nginx / Apache2)

> **Note:** certificate delivery uses the official Azure Key Vault VM extension, the same as on
> Windows — the bot never pushes certificate bytes itself. The vhost config points at a stable path
> that never changes across renewals — see [Requirements](requirements.md).

> **Remote Desktop Gateway is supported too.** Tick **Remote Desktop Gateway** for a machine that
> runs the RD Gateway role. Like IIS it uses the certificate the Key Vault extension already put in
> the machine's store: after each renewal the bot selects it as the gateway's SSL certificate
> (the same setting as RD Gateway Manager → Properties → SSL Certificate) and restarts the
> `TSGateway` service, which briefly drops the gateway connections open at that moment. It needs
> no extra settings and no extra access. The role service must already be installed.
>
> **A whole Remote Desktop Services deployment** (Gateway, Web Access, Publishing and Redirector
> managed by a Connection Broker) is covered by **Remote Desktop Services (Connection Broker)**
> instead. Register it on the *Connection Broker*. The machine fetches the certificate from Key Vault
> itself (same identity and `Key Vault Secrets User` role as the extension, but not the extension's
> copy: that key can't be exported to the other role servers) and sets it on every role the deployment
> has with `Set-RDCertificate`, skipping roles already on the certificate. Each role's services
> restart, which briefly drops connections.

```
1. Certificate renewed
   ↓
2. Bot ensures the Azure Key Vault VM extension (KeyVaultForLinux) is installed on the
   machine and observes this certificate's Key Vault secret URI, with an ACL granting
   the configured serviceUser read access to the private key
   ↓
3. Bot bumps the extension's forceUpdateTag so it re-syncs promptly
   ↓
4. The extension itself — not the bot, not a script — downloads the certificate and
   writes it under /var/lib/waagent/Microsoft.Azure.KeyVault.Store/ as a stable symlink
   ↓
5. Bot triggers runCommand with agents/nginx/Reload-Cert.sh (or apache2's): waits for
   the symlink to reflect the expected thumbprint, then reloads the web server and
   verifies it's still active afterward
```

No certificate bytes ever pass through the bot's ARM control plane — the extension talks to Key
Vault directly using the machine's own identity, and the reload script never touches Key Vault at
all. Your Nginx/Apache2 config is set up **once**, pointing at the extension's stable symlink path
(`/var/lib/waagent/Microsoft.Azure.KeyVault.Store/<vault>.<cert>.pem`/`.keyid`) — it never needs to
change across renewals.

### Windows (IIS, optional)

> **Note:** certificate delivery uses the official Azure Key Vault VM extension. IIS is optional —
> a target with no site name configured gets the certificate kept up to date in its store but is
> never touched by `runCommand` at all.

> **Apache is supported here too.** Unlike IIS, Apache reads PEM files rather than the Windows
> certificate store, so for that service the machine fetches the certificate from Key Vault itself
> using its own managed identity — on Arc, via the Connected Machine agent's Hybrid Instance
> Metadata Service. No extra access is needed: it's the same identity and the same
> `Key Vault Secrets User` role the Key Vault extension already requires. See
> [Native Azure Virtual Machines — Requirements](../azure-virtual-machines/requirements.md) for the vhost setup, which is
> identical on both platforms.

```
1. Certificate renewed
   ↓
2. Bot ensures the Azure Key Vault VM extension is installed on the machine and
   observes this certificate's Key Vault secret URI
   ↓
3. Bot bumps the extension's forceUpdateTag so it re-syncs promptly
   ↓
4. The extension itself — not the bot, not a script — downloads the certificate
   and installs it into Cert:\LocalMachine\My
   ↓
5. IIS site name configured on this target?
   ├─ No  → done. Nothing else runs on the machine.
   └─ Yes → bot triggers Arc's runCommand with agents/windows-iis/Bind-Cert.ps1:
            waits for the thumbprint to land, rebinds IIS's HTTPS binding(s), and
            verifies the binding actually resolves to the expected thumbprint afterward
```

No certificate bytes ever pass through the bot's ARM control plane for the Windows target — the
extension talks to Key Vault directly using the machine's own identity, and `Bind-Cert.ps1` (when
it runs) never touches Key Vault at all.

## In This Guide

- [Requirements](requirements.md) — one-time prerequisites on the Arc machine
- [`access.md`](access.md) — RBAC roles and how to grant them
- [`configuration.md`](configuration.md) — registering the target in the web UI, and verifying it worked
- [`troubleshooting.md`](troubleshooting.md) — common issues

## See Also

- [Native Azure Virtual Machines](../azure-virtual-machines/README.md) — same mechanics, non-Arc VMs
- [Distribution Engine](../../../../Development/docs/applications/distribution-engine.md) — how distribution works across all targets
- [Setup Guides Index](../README.md) — all distribution targets
