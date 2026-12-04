# Application Gateways — Configuration

## Setup in Web UI

1. Open the web UI → **Automation** page
2. Click **+ Add Target**
3. **Certificate:** select the certificate to deploy
4. **Target type:** select **Azure Application Gateway**
5. **Application Gateway Name:** pick it from the list. It only shows resources this bot has been granted
   access to, across every subscription it can see.
6. **Not in the list?** Click **Enter manually** and type the subscription ID (blank = the bot's
   own subscription), resource group and name. A missing resource usually means the bot has no
   role on it yet; see [Access](access.md).
7. **Certificate source:** **Key Vault reference** (default, needs the gateway-side setup in
   [Requirements](requirements.md)) or **Direct PFX upload** (no
   gateway-side setup — the bot embeds the certificate directly)
8. **SSL Certificate Name:** a **free-form name you choose** for the SSL certificate entry on the
   gateway (e.g. `my-cert`) — it does **not** need to already exist. The bot creates this entry
   automatically on the gateway the first time it distributes to this target, for both certificate
   sources; there's no need to pre-create or bind anything via the Azure Portal first.
9. Click **Save**

## Verify Setup

1. Go to your Application Gateway in Azure Portal
2. **Settings** → **SSL certificates** — you should see the SSL certificate entry you specified,
   either with a Key Vault reference (`keyVaultReference` source) or as an uploaded certificate
   (`pfx` source)
3. **Settings** → **Listeners** — verify at least one HTTPS listener references this SSL
   certificate
4. (Optional) Manually trigger redistribution via **Automation** page → target → **Redistribute**
5. Check Application Insights logs to confirm distribution succeeded

## See Also

- [`access.md`](access.md) — RBAC required before this step will succeed
- [`troubleshooting.md`](troubleshooting.md) — if distribution fails
