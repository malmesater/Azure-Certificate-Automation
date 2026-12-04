# App Service Sites — Configuration

## Setup in Web UI

1. Open the web UI → **Automation** page
2. Click **+ Add Target**
3. **Certificate:** select the certificate to deploy
4. **Target type:** select **Azure App Service**
5. **Site Name:** pick it from the list. It only shows resources this bot has been granted
   access to, across every subscription it can see.
6. **Not in the list?** Click **Enter manually** and type the subscription ID (blank = the bot's
   own subscription), resource group and name. A missing resource usually means the bot has no
   role on it yet; see [Access](access.md).
7. Click **Save**

## Verify Setup

1. Go to your App Service in Azure Portal
2. Click **Certificates** (left menu, under Settings) — you should see the certificate from Key
   Vault imported
3. Go to **Custom domains** (left menu)
   - Each domain's hostname should be **Secured** with TLS/SSL
   - The certificate should be the one just deployed

## See Also

- [`access.md`](access.md) — RBAC required before this step will succeed
- [`troubleshooting.md`](troubleshooting.md) — if distribution fails
