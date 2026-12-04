# Container Apps — Configuration

## Setup in Web UI

1. Open the web UI → **Automation** page
2. Click **+ Add Target**
3. **Certificate:** select the certificate
4. **Target type:** select **Azure Container Apps**
5. **Container App name:** pick it from the list. It only shows resources this bot has been granted
   access to, across every subscription it can see.
6. **Not in the list?** Click **Enter manually** and type the subscription ID (blank = the bot's
   own subscription), resource group and name. A missing resource usually means the bot has no
   role on it yet; see [Access](access.md).
7. **Managed Environment name:** (required) name of the environment the certificate is uploaded to
8. **Managed Environment resource group:** leave blank unless the environment lives in a different
   resource group than the app
9. **Certificate source:** `keyVaultReference` (default) or `pfx`
10. **Managed identity resource ID:** leave blank to use the environment's system-assigned identity
    (only shown for `keyVaultReference`)
11. Click **Save**

## Verify Setup

1. Go to the Container App in Azure Portal → **Custom domains** — the certificate's DNS name(s)
   should show a bound certificate
2. Go to the Managed Environment → **Certificates** — the certificate should be listed, with a
   thumbprint matching the current Key Vault certificate version

## See Also

- [`access.md`](access.md) — RBAC required before this step will succeed
- [`troubleshooting.md`](troubleshooting.md) — if distribution fails
