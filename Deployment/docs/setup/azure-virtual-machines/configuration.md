# Native Azure Virtual Machines — Configuration

## Setup in Web UI

1. Open the web UI → **Automation** page
2. Click **+ Add Target**
3. **Certificate:** select the certificate (e.g. `autocert-example-com-cert`)
4. **Target type:** select **Virtual Machine**, then **Azure** and the VM's OS
5. **VM Name:** pick it from the list. It only shows resources this bot has been granted
   access to, across every subscription it can see.
6. **Not in the list?** Click **Enter manually** and type the subscription ID (blank = the bot's
   own subscription), resource group and name. A missing resource usually means the bot has no
   role on it yet; see [Access](access.md).
7. **Services:** tick the web server(s) actually running on this machine — Nginx and/or Apache2 on
   Linux, IIS, Apache2 and/or Remote Desktop Gateway on Windows. Leave everything unticked for a
   machine that only needs the certificate kept up to date in its store or on disk, with nothing
   reloaded. Remote Desktop Gateway needs no further settings: the bot selects the renewed
   certificate as the gateway's SSL certificate and restarts the `TSGateway` service (this briefly
   drops open gateway connections). For a whole Remote Desktop Services deployment (Gateway, Web
   Access, Publishing, Redirector) tick Remote Desktop Services (Connection Broker) on the broker
   instead — it sets the certificate on every role the deployment has.
8. **Service User** (Linux only, optional): the OS user (or group) your web server runs as —
   commonly `www-data` on Ubuntu/Debian, `nginx`/`apache` on RHEL-family distros. Grants that user
   read access to the private key via the Key Vault extension's own ACL mechanism. Leave blank only
   if you've arranged read access another way — the key is root-only by default, and the reload
   step will fail with a permission error until it can actually read the key.
9. **IIS Site Name** (Windows, required when IIS is ticked): the site whose HTTPS binding(s) get
   rebound after each renewal.
   - **Hostname** (optional): pick one of the certificate's DNS names to scope the rebind to just
     that host header's binding. Leave on "All bindings on this site" to rebind every HTTPS
     binding on the site regardless of host header (the default).
10. **Apache settings** (Windows, optional when Apache2 is ticked) — all three have defaults, so
    leave them blank unless your install differs:
    - **Apache service name:** the Windows service Apache is registered under. Default `Apache2.4`.
    - **Certificate path** / **Private key path:** where the full-chain and private-key PEM files
      are written. Default `C:\ProgramData\AutoCert\apache2\<certificate>\fullchain.pem` and
      `…\privkey.pem`. These paths never change across renewals — point your vhost at them once.
11. Click **Save**


## Verify Setup

**Linux**, after distribution completes:

```bash
ssh <vm-ip>

# Check the Key Vault extension is installed and its provisioning state
az vm extension show --resource-group <rg> --vm-name <vm-name> --name AzureKeyVaultForLinux

# Check the certificate landed under the extension's stable symlink
ls -la /var/lib/waagent/Microsoft.Azure.KeyVault.Store/
# Should see: <keyvault-name>.<cert-name>.pem, <keyvault-name>.<cert-name>.keyid

# Confirm the web server actually reloaded for it
sudo systemctl status nginx    # or apache2 — should show a recent "Reloaded" entry
```

**Windows**, after distribution:

```powershell
# RDP to VM or use Azure VM Run Command

# Check the Key Vault extension is installed and its provisioning state
Get-AzVMExtension -ResourceGroupName <rg> -VMName <vm-name> -Name AzureKeyVaultForWindows

# Check the certificate landed in the store
Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.Subject -match '<your-domain>' }

# If IIS is ticked, check the binding
Get-WebBinding -Name "<site-name>" -Protocol https

# If Apache2 is ticked, check the PEM files and that Apache picked them up
Get-ChildItem C:\ProgramData\AutoCert\apache2\<cert-name>\
# Should see: fullchain.pem, privkey.pem
Get-Service Apache2.4
Get-Content C:\ProgramData\AutoCert\Logs\reload-cert-<cert-name>-apache2.log -Tail 20
```

## Reload the Web Server (Linux)

This happens automatically — the bot pushes a small script after every renewal that waits for the
extension to sync, then reloads nginx/apache2. There's nothing to wire up. If a reload didn't
happen when you expected one, see [`troubleshooting.md`](troubleshooting.md).

## See Also

- [`access.md`](access.md) — RBAC required before this step will succeed
- [`troubleshooting.md`](troubleshooting.md) — if distribution fails
