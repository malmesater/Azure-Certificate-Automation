# Arc-Enabled Machines — Configuration

## Setup in Web UI

1. Open the web UI → **Automation** page
2. Click **+ Add Target**
3. **Certificate:** select the certificate (e.g. `autocert-example-com-cert`)
4. **Target type:** select **Azure Arc Linux - Nginx**, **Azure Arc Linux - Apache2**, or
   **Azure Arc Windows**
5. **Machine Name:** pick it from the list. It only shows resources this bot has been granted
   access to, across every subscription it can see.
6. **Not in the list?** Click **Enter manually** and type the subscription ID (blank = the bot's
   own subscription), resource group and name. A missing resource usually means the bot has no
   role on it yet; see [Access](access.md).
7. **Service User** (Linux only, optional): the OS user (or group) your web server runs as —
   commonly `www-data` on Ubuntu/Debian, `nginx`/`apache` on RHEL-family distros. Grants that user
   read access to the private key via the Key Vault extension's own ACL mechanism. Leave blank only
   if you've arranged read access another way — the key is root-only by default, and the reload
   step will fail with a permission error until it can actually read the key.
8. **This machine runs IIS** (Windows only, optional checkbox): leave unchecked if this machine has
   no IIS. When checked:
   - **IIS Site Name:** the site whose HTTPS binding(s) get rebound after each renewal.
   - **Hostname** (optional): pick one of the certificate's DNS names to scope the rebind to just
     that host header's binding. Leave on "All bindings on this site" to rebind every HTTPS
     binding on the site regardless of host header (the previous, still-default behavior).
9. Click **Save**

## Verify Setup

**Linux**, after distribution completes:

```bash
ssh <machine-ip>

# Check the Key Vault extension is installed and its provisioning state
az connectedmachine extension show --resource-group <rg> --machine-name <machine-name> --name AzureKeyVaultForLinux

# Check the certificate landed under the extension's stable symlink
ls -la /var/lib/waagent/Microsoft.Azure.KeyVault.Store/
# Should see: <keyvault-name>.<cert-name>.pem, <keyvault-name>.<cert-name>.keyid

# Confirm the web server actually reloaded for it
sudo systemctl status nginx    # or apache2 — should show a recent "Reloaded" entry
```

**Windows**, after distribution:

```powershell
# RDP to machine or use Arc runCommand

# Check the Key Vault extension is installed and its provisioning state
Get-AzConnectedMachineExtension -ResourceGroupName <rg> -MachineName <machine-name> -Name AzureKeyVaultForWindows

# Check the certificate landed in the store
Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.Subject -match '<your-domain>' }

# If a site name is configured, check the IIS binding
Get-WebBinding -Name "<site-name>" -Protocol https
```

## Reload the Web Server (Linux)

This happens automatically — the bot pushes a small script after every renewal that waits for the
extension to sync, then reloads nginx/apache2. There's nothing to wire up. If a reload didn't
happen when you expected one, see [`troubleshooting.md`](troubleshooting.md).

## See Also

- [`access.md`](access.md) — RBAC required before this step will succeed
- [`troubleshooting.md`](troubleshooting.md) — if distribution fails
