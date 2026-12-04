# Arc-Enabled Machines — Troubleshooting

## Linux

| Issue | Solution |
| --- | --- |
| **Arc machine offline** | Verify machine is online: `az connectedmachine show` |
| **Distribution fails ensuring the Key Vault extension** | Check the Arc machine is online and authenticated; verify its managed identity has `Key Vault Secrets User` on the bot's Key Vault; check the extension's own status via `az connectedmachine extension show --name AzureKeyVaultForLinux` |
| **Certificate not appearing under `/var/lib/waagent/Microsoft.Azure.KeyVault.Store/`** | The extension syncs on its own polling interval, not instantly — allow a few minutes; check `/var/log/azure/Microsoft.Azure.KeyVault.KeyVaultForLinux/*` on the machine |
| **Distribution shows "cert-not-synced-timeout"** | `Reload-Cert.sh` waited ~5 minutes and the extension never synced the certificate — check the extension's own status/logs on the machine; verify Key Vault RBAC on the machine's identity |
| **"Permission denied" reloading nginx/apache2** | The private key is root-only until you set `parameters.serviceUser` on the target to the OS user your web server runs as (commonly `www-data` on Ubuntu/Debian, `nginx`/`apache` on RHEL) — see [Requirements](requirements.md#3-linux-only-configure-the-web-server-vhost-arc) |
| **Nginx/Apache2 still using old cert after a successful distribution** | Run `sudo systemctl reload nginx` / `apache2` manually and check `nginx -t` / `apache2ctl configtest` for a config error the reload script would have caught too |
| **Distribution shows "Thumbprint mismatch" error** | The script reported a different thumbprint than expected — verify the certificate in Key Vault is the correct version; manually trigger redistribution via the Automation page |
| **Extension keeps retrying with `Chain validation failed with critical error: self-signed certificate in certificate chain (code: 19)`** | The issuing CA's root isn't in this machine's trust store — near-certain if the certificate came from a staging/private ACME CA. Linux is much stricter about certificate trust than Windows at distribution time — see [Linux vs. Windows: certificate trust strictness](../../../../Development/docs/applications/distribution-engine.md#linux-vs-windows-certificate-trust-strictness). Either issue from a CA with a publicly-trusted root (e.g. Let's Encrypt) for Linux targets, or install the staging CA's root into the machine's OS trust store (`update-ca-certificates` on Ubuntu/Debian). |

## Windows

| Issue | Solution |
| --- | --- |
| **Distribution fails ensuring the Key Vault extension** | Check the Arc machine is online and authenticated; verify its managed identity has "Key Vault Secrets User" on the bot's Key Vault |
| **Certificate not appearing in the certificate store** | The extension syncs on its own polling interval, not instantly — allow a few minutes; check the extension's status via `Get-AzConnectedMachineExtension`; verify `Cert:\LocalMachine\My` directly on the machine |
| **Certificate in store but IIS binding not updated (site name configured)** | Run `agents/windows-iis/Bind-Cert.ps1` manually (via Arc runCommand) and check logs — it will wait for the certificate itself if the extension hasn't synced yet |
| **Distribution shows "cert-not-synced-timeout"** | `Bind-Cert.ps1` waited ~5 minutes and the extension never synced the certificate — check the extension's own status/logs on the machine; verify Key Vault RBAC on the machine's identity |
| **"Access Denied" in PowerShell script** | Run as Administrator; verify the machine's identity has Key Vault access |

## See Also

- [Setup Guides Index](../README.md) — general troubleshooting for permissions issues
- [Troubleshooting](../../troubleshooting/README.md) — repo-wide troubleshooting guide

## Apache (Windows)

Every code below also applies to native Azure VMs — see
[azure-virtual-machines/troubleshooting.md](../azure-virtual-machines/troubleshooting.md#apache-windows)
for the shared ones. These are the Arc-specific ones.

| Issue | Solution |
|-------|----------|
| **`arc-imds-unreachable`** | The Connected Machine agent isn't answering on `localhost:40342`. Check `Get-Service himds` and `azcmagent show` on the machine |
| **`arc-challenge-missing`** | The identity endpoint answered, but not with the expected 401 challenge. Usually an unhealthy or partially-onboarded agent — `azcmagent show` reports the agent and connection status |
| **`arc-challenge-file-missing` / `arc-challenge-unreadable`** | The challenge file the agent pointed at is gone or unreadable. It is readable only by local administrators; Run Command executes as SYSTEM, which qualifies, so this usually means the agent is mid-restart — retry distribution |
| **`arc-token-failed`** | The agent rejected the challenge response. Confirm the machine has a system-assigned managed identity (`az connectedmachine show --query identity`) and that it holds `Key Vault Secrets User` on the bot's vault |
