# Native Azure Virtual Machines — Requirements

One-time, manual prerequisites on the VM itself — things this deployment cannot automate, the same
way it can't enable a managed identity on an Application Gateway or API Management service.
Complete this page **before** registering the VM on the web UI's Automation page.

This is the mirror image of [`access.md`](access.md): `access.md` covers what the **bot's**
identity needs (which this deployment largely automates via `Deployment/settings/*.json`); this
page covers what the **VM itself** needs, which it never can.

## 1. Enable Managed Identity

The VM must have a managed identity (system-assigned or user-assigned) — this is a **one-time
setup step the bot cannot automate**:

```powershell
# Enable system-assigned identity
az vm identity assign --resource-group <rg> --name <vm-name>

# Or assign an existing user-assigned identity
az vm identity assign --resource-group <rg> --name <vm-name> --identities <identity-resource-id>
```

## 2. Grant Key Vault Access

See [`access.md`](access.md) for the exact role and commands — this is what the Azure Key Vault VM
extension itself (Linux and Windows both) authenticates with.

## 3. Linux Only: Configure the Web Server Vhost (Native VM)

Certificate delivery on Linux works the same way it does on Windows: the Azure Key Vault VM
extension (`KeyVaultForLinux`) syncs the certificate onto the VM on its own — the bot never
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
Azure Linux 3.0/4.0, and RHEL 9 — confirm your VM is one of these before registering a Linux
target.

## 4. Windows Only: IIS Binding (only when registering with IIS ticked)

Skip this step entirely for a Windows VM with no IIS. Otherwise, in IIS Manager: select your
website → **Bindings** → add an HTTPS binding (or edit an existing one) → for certificate, choose
**Select later** or browse to a placeholder. The bot's first distribution rebinds it to the real
certificate.

## 5. Windows Only: Apache vhost (only when registering with Apache2 ticked)

Identical on native Azure VMs and Azure Arc-enabled machines.

Point your vhost at the two paths the bot writes, then never touch them again — they are stable
across every renewal:

```apache
SSLCertificateFile    "C:/ProgramData/AutoCert/apache2/<cert-name>/fullchain.pem"
SSLCertificateKeyFile "C:/ProgramData/AutoCert/apache2/<cert-name>/privkey.pem"
```

Use forward slashes, which Apache accepts on Windows and which avoid escaping problems in
`httpd.conf`. Override the locations on the target itself if your install keeps certificates
elsewhere.

Two things worth knowing before you register the target:

- **Apache reads PEM files, not the Windows certificate store.** The Key Vault VM extension imports
  the private key as non-exportable, so for this service the machine fetches the certificate from
  Key Vault itself using its own managed identity — the same identity and the same `Key Vault
  Secrets User` role the extension already needs, so there is nothing extra to grant. The private
  key's directory is locked to SYSTEM and Administrators on every renewal.
- **The certificate must be RSA.** An EC certificate fails with an explicit error rather than
  writing a key file Apache can't load.

Apache is restarted with `httpd -k restart` after each renewal. On Windows that recycles the single
child process, so in-flight connections can drop briefly — plan renewals accordingly if that
matters.

Once these are in place, continue to [`access.md`](access.md) to grant the bot and the machine the
roles they need.

## See Also

- [Setup Guide](README.md) — how native VM distribution works
- [Arc-Enabled Machines — Requirements](../azure-arc-machines/requirements.md) — the same vhost
  setup for Arc-enabled machines
- [Setup Guides Index](../README.md) — all distribution targets
