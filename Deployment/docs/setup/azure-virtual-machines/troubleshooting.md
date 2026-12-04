# Native Azure Virtual Machines — Troubleshooting

## Linux

| Issue | Solution |
| --- | --- |
| **VM offline or unreachable** | Verify the VM is online and accessible: `az vm show --resource-group <rg> --name <vm-name>` |
| **Distribution fails ensuring the Key Vault extension** | Check the VM is online and accessible; verify its managed identity has `Key Vault Secrets User` on the bot's Key Vault; check the extension's own status via `az vm extension show --name KeyVaultForLinux` |
| **Certificate not appearing under `/var/lib/waagent/Microsoft.Azure.KeyVault.Store/`** | The extension syncs on its own polling interval, not instantly — allow a few minutes; check `/var/log/azure/Microsoft.Azure.KeyVault.KeyVaultForLinux/*` on the VM |
| **Distribution shows "cert-not-synced-timeout"** | `Reload-Cert.sh` waited ~5 minutes and the extension never synced the certificate — check the extension's own status/logs on the VM; verify Key Vault RBAC on the VM's identity |
| **"Permission denied" reloading nginx/apache2** | The private key is root-only until you set `parameters.serviceUser` on the target to the OS user your web server runs as (commonly `www-data` on Ubuntu/Debian, `nginx`/`apache` on RHEL) — see [Requirements](requirements.md#3-linux-only-configure-the-web-server-vhost-native-vm) |
| **Nginx/Apache2 still using old cert after a successful distribution** | Run `sudo systemctl reload nginx` / `apache2` manually and check `nginx -t` / `apache2ctl configtest` for a config error the reload script would have caught too |
| **Distribution shows "Thumbprint mismatch" error** | The script reported a different thumbprint than expected — verify the certificate in Key Vault is the correct version; manually trigger redistribution via the Automation page |
| **Extension keeps retrying with `Chain validation failed with critical error: self-signed certificate in certificate chain (code: 19)`** | The issuing CA's root isn't in this machine's trust store — near-certain if the certificate came from a staging/private ACME CA. Linux is much stricter about certificate trust than Windows at distribution time — see [Linux vs. Windows: certificate trust strictness](../../../../Development/docs/applications/distribution-engine.md#linux-vs-windows-certificate-trust-strictness). Either issue from a CA with a publicly-trusted root (e.g. Let's Encrypt) for Linux targets, or install the staging CA's root into the VM's OS trust store (`update-ca-certificates` on Ubuntu/Debian). |

## Windows

| Issue | Solution |
| --- | --- |
| **Distribution fails ensuring the Key Vault extension** | Check the VM is online and accessible; verify its managed identity has "Key Vault Secrets User" on the bot's Key Vault; check the extension's own status via `Get-AzVMExtension` |
| **Certificate not appearing in the certificate store** | The extension syncs on its own polling interval, not instantly — allow a few minutes; verify `Cert:\LocalMachine\My` directly on the VM |
| **Certificate in store but IIS binding not updated (site name configured)** | Run `agents/windows-iis/Bind-Cert.ps1` manually via Azure VM Run Command and check logs |
| **Distribution shows "cert-not-synced-timeout"** | `Bind-Cert.ps1` waited ~5 minutes and the extension never synced the certificate — check the extension's own status/logs on the VM; verify Key Vault RBAC on the VM's identity |
| **Distribution shows "Thumbprint mismatch" error** | The script reported a different thumbprint than expected — verify the certificate in Key Vault is the correct version; manually trigger redistribution via the Automation page |
| **IIS binding was removed during/after install** | Manually add the HTTPS binding back to the IIS site, then trigger redistribution |

## See Also

- [Setup Guides Index](../README.md) — general troubleshooting for permissions issues
- [Troubleshooting](../../troubleshooting/README.md) — repo-wide troubleshooting guide

## Apache (Windows)

| Issue | Solution |
|-------|----------|
| **`imds-token-failed`** | The VM has no system-assigned managed identity, or it's disabled. Enable it, then retry distribution |
| **`keyvault-fetch-failed`** | The VM's identity is missing `Key Vault Secrets User` on the bot's Key Vault. It needs this for Apache even though the Key Vault extension already works — same role, same identity, so granting it once covers both |
| **`thumbprint-mismatch`** | Key Vault returned a different certificate version than the bot expected. Usually resolves on its own within a minute; if it persists, trigger redistribution from the Automation page |
| **`unsupported-key-type`** | The certificate is EC. Apache targets need an RSA certificate — re-issue it with key type RSA |
| **`apache-service-not-found`** | The service name doesn't match. Check `Get-Service *Apache*` on the VM and set the target's **Apache service name** accordingly |
| **`apache-config-invalid`** | `httpd -t` failed, so Apache was deliberately not restarted — the new PEM files are on disk but not loaded. Run `httpd -t` on the VM to see the error; most often the vhost points at a path that doesn't match the target's configured certificate/key paths |
| **`apache-restart-failed` / `apache-not-running-after-restart`** | Apache did not come back. Check the Apache error log and `Get-EventLog -LogName Application -Source Apache*` |
| **Apache still serving the old certificate** | Confirm `SSLCertificateFile`/`SSLCertificateKeyFile` point at the paths the target writes — see `C:\ProgramData\AutoCert\Logs\reload-cert-<cert-name>-apache2.log` for the exact locations used |
