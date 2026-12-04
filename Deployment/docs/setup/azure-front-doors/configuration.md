# Front Door / CDN Profiles — Configuration

## Setup in Web UI

1. Open the web UI → **Automation** page
2. Click **+ Add Target**
3. **Certificate:** select the certificate
4. **Target type:** select **Azure Front Door**
5. **Profile Name:** pick it from the list. It only shows resources this bot has been granted
   access to, across every subscription it can see.
6. **Not in the list?** Click **Enter manually** and type the subscription ID (blank = the bot's
   own subscription), resource group and name. A missing resource usually means the bot has no
   role on it yet; see [Access](access.md).
7. **Endpoint Name:** (required) name of the endpoint
8. **Route Name:** (required) name of the route
9. Click **Save**

## Verify Setup

1. Go to the Front Door profile in Azure Portal
2. **Settings** → **Domains** — you should see custom domains with TLS/SSL status
3. **Routes** — for each route, **Certificate** should reference the one just deployed

## See Also

- [`access.md`](access.md) — RBAC required before this step will succeed
- [`troubleshooting.md`](troubleshooting.md) — if distribution fails
