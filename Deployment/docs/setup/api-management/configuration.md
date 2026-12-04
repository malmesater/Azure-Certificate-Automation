# API Management — Configuration

## Setup in Web UI

1. Open the web UI → **Automation** page
2. Click **+ Add Target**
3. **Certificate:** select the certificate to deploy
4. **Target type:** select **Azure API Management**
5. **API Management service name:** pick it from the list. It only shows resources this bot has been granted
   access to, across every subscription it can see.
6. **Not in the list?** Click **Enter manually** and type the subscription ID (blank = the bot's
   own subscription), resource group and name. A missing resource usually means the bot has no
   role on it yet; see [Access](access.md).
7. **Custom domain hostname:** the hostname to bind (e.g. `api.contoso.com`). The bot creates the
   CNAME to the service's default hostname when the zone is one it manages; otherwise create it
   first (see [Requirements](requirements.md#3-custom-domain-dns))
8. **Endpoint:** which API Management endpoint this hostname is for — almost always **Gateway**
   (API traffic); the others (Developer portal, Management, SCM, self-hosted gateway config API)
   are only available on some tiers
9. **Certificate source:** **Key Vault reference** (default, needs the service-side setup in
   [Requirements](requirements.md)) or **Direct PFX upload** (no service-side setup — the bot
   embeds the certificate directly, but pays the infrastructure-lockout PATCH on every rotation
   instead of only the first bind — see [`README.md`](README.md))
10. **Managed identity client ID** (optional, Key Vault reference source only): leave blank to use
    the service's system-assigned identity, or set a specific user-assigned identity's client ID
11. **Default SSL binding** / **Negotiate client certificate** (optional): only relevant with
    multiple custom domains or client-certificate authentication on the Gateway endpoint — leave
    both off unless you know you need them
12. Click **Save**

## Verify Setup

1. Go to your API Management service in Azure Portal
2. **Custom domains** — you should see the hostname you specified, either backed by a Key Vault
   certificate (`keyVaultReference` source) or an uploaded certificate (`pfx` source)
3. (Optional) Manually trigger redistribution via **Automation** page → target → **Redistribute**
   — expect this to take 15+ minutes (up to ~80 observed) the first time, since applying a new
   hostname configuration is a service infrastructure operation; a routine rotation afterward
   (Key Vault reference source, unchanged binding) completes immediately with no infrastructure
   operation at all
4. Check Application Insights logs to confirm distribution succeeded

## See Also

- [`access.md`](access.md) — RBAC required before this step will succeed
- [`troubleshooting.md`](troubleshooting.md) — if distribution fails
