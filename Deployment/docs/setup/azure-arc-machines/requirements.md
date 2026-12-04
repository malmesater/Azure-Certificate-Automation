# Arc-Enabled Machines — Requirements

One-time, manual prerequisites on the machine itself — things this deployment cannot automate, the
same way it can't enable a managed identity on an Application Gateway or API Management service.
Complete this page **before** registering the machine on the web UI's Automation page.

This is the mirror image of [`access.md`](access.md): `access.md` covers what the **bot's**
identity needs (which this deployment largely automates via `Deployment/settings/*.json`); this
page covers what the **machine itself** needs, which it never can.

All of these are manual.

## 1. Enable Azure Arc

**Linux:**

```bash
curl -s https://aka.ms/azcmagent | bash
azcmagent connect --resource-group <rg> --location <location>
```

**Windows** (PowerShell as Administrator):

```powershell
Invoke-WebRequest -Uri https://aka.ms/azcmagent -OutFile AzureConnectedMachineAgent.msi
msiexec /i AzureConnectedMachineAgent.msi /qn
```

Then authenticate and connect (see the Azure Portal's Arc onboarding flow for exact steps). Either
way, this provisions the machine's system-assigned managed identity.

## 2. Grant Key Vault Access

See [`access.md`](access.md) for the exact role and commands — this is what the Azure Key Vault VM
extension itself (Linux and Windows both) authenticates with.

## 3. Linux Only: Configure the Web Server Vhost (Arc)

Certificate delivery on Linux works the same way it does on Windows: the Azure Key Vault VM
extension (`KeyVaultForLinux`) syncs the certificate onto the machine on its own — the bot never
transmits certificate bytes. The extension writes a **stable symlink** that always points at the
current certificate/key, so the vhost config only needs to be set up **once**, pointing at:

```
/var/lib/waagent/Microsoft.Azure.KeyVault.Store/<keyvault-name>.<certificate-name>.pem     ← full chain
/var/lib/waagent/Microsoft.Azure.KeyVault.Store/<keyvault-name>.<certificate-name>.keyid   ← private key
```

Replace `<keyvault-name>` with the bot's Key Vault name and `<certificate-name>` with the Key Vault
secret name (matches what you register the target with). This path never changes across
renewals — no repointing, no restart of this step required later.

```nginx
server {
    listen 443 ssl http2;
    server_name example.com www.example.com;

    ssl_certificate /var/lib/waagent/Microsoft.Azure.KeyVault.Store/my-vault.example-com.pem;
    ssl_certificate_key /var/lib/waagent/Microsoft.Azure.KeyVault.Store/my-vault.example-com.keyid;

    # ... rest of config
}
```

```apache
<VirtualHost *:443>
    ServerName example.com
    ServerAlias www.example.com

    SSLEngine on
    SSLCertificateFile /var/lib/waagent/Microsoft.Azure.KeyVault.Store/my-vault.example-com.pem
    SSLCertificateKeyFile /var/lib/waagent/Microsoft.Azure.KeyVault.Store/my-vault.example-com.keyid

    # ... rest of config
</VirtualHost>
```

**Reload after rotation is automatic** — the bot pushes a small script after every renewal that
waits for the extension to sync, then reloads nginx/apache2 for you. There's nothing to wire up
for this.

**The private key is root-only by default.** nginx/apache2 don't normally run as root, so unless
you grant read access, the first reload will fail with a permission error. When registering the
target, set `parameters.serviceUser` to the OS user (or group) your web server runs as — commonly
`www-data` on Ubuntu/Debian, `nginx` or `apache` on RHEL-family distros. Check with
`ps -o user= -C nginx` (or `apache2`/`httpd`) if you're not sure. Leaving it blank is allowed but
not recommended: the extension applies no ACL and the reload script will fail loudly rather than
the bot guessing a default that's wrong for your distro.

**Supported distros:** `KeyVaultForLinux` (the version this bot uses) only supports Ubuntu 24.04,
Azure Linux 3.0/4.0, and RHEL 9 — confirm your machine is one of these before registering a Linux
target.

## 4. Windows Only: IIS Binding (only if registering with a site name)

Skip this step entirely for a plain Arc Windows machine with no IIS. Otherwise, in IIS Manager:
select your website → **Bindings** → add an HTTPS binding (or edit an existing one) → for
certificate, choose **Select later** or browse to a placeholder. The bot's first distribution
rebinds it to the real certificate.

Once these are in place, continue to [`access.md`](access.md) to grant the bot and the machine the
roles they need.

## See Also

- [Setup Guide](README.md) — how Arc-enabled machine distribution works
- [Native Azure Virtual Machines — Requirements](../azure-virtual-machines/requirements.md) — the
  same vhost setup for non-Arc VMs
- [Setup Guides Index](../README.md) — all distribution targets
