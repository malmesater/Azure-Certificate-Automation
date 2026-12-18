# Non-Azure DNS Providers — Setup

Complete credential setup for every non-Azure DNS provider. None of these use Azure RBAC — access
is an API key/token entered directly on the web UI's **Setup** page, and there's nothing to add to
`Deployment/settings/default.settings.json`.

| Provider | Best For |
| --- | --- |
| [Cloudflare](#cloudflare) | Domains on Cloudflare |
| [Route 53](#route-53-aws) | Domains on AWS |
| [GoDaddy](#godaddy) | Domains on GoDaddy |
| [OVH](#ovh) | Domains on OVH (European provider) |
| [Gandi](#gandi) | Domains on Gandi |
| [DNS Made Easy](#dns-made-easy) | Domains on DNS Made Easy |
| [PowerDNS](#powerdns) | Self-hosted PowerDNS infrastructure |
| [Akamai Edge DNS](#akamai-edge-dns) | Akamai customers |
| [TransIP](#transip) | Dutch hosting provider |
| [United Domains](#united-domains) | German/European registrar |
| [Regfish](#regfish) | German registrar |
| [Ionos](#ionos) | Ionos/1&1 domains |
| [Custom DNS (Webhook)](#custom-dns-webhook) | Custom DNS infrastructure not listed above |

---

## Cloudflare

### Get API Token

1. Go to [Cloudflare Dashboard](https://dash.cloudflare.com/)
2. Click your profile (bottom left) → **API Tokens**
3. Click **Create Token**
4. Use template: **Edit zone DNS**
5. **Permissions:** Zone → DNS → Edit
6. **Zone Resources:** select your domain(s)
7. Click **Create Token** and copy it

### Credentials in Web UI

1. Web UI → **Setup** page → select **Cloudflare**
2. **API Token:** paste your token
3. Save

Use an API token. A Global API Key does **not** work here: the bot authenticates with
`Authorization: Bearer <token>`, which Cloudflare accepts only for API tokens.

---

## Route 53 (AWS)

### Create AWS IAM User

1. Go to [AWS IAM Console](https://console.aws.amazon.com/iam/)
2. **Users** → **Create user**
3. Attach an inline policy:

```json
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Effect": "Allow",
      "Action": "route53:ListHostedZones",
      "Resource": "*"
    },
    {
      "Effect": "Allow",
      "Action": [
        "route53:ListResourceRecordSets",
        "route53:ChangeResourceRecordSets"
      ],
      "Resource": "arn:aws:route53:::hostedzone/*"
    }
  ]
}
```

The bot lists hosted zones to find the one that holds each domain, and lists record sets to find
the TXT records it removes after validation, so all three actions are needed.

4. **Security credentials** → **Create access key**
5. Copy the **Access Key ID** and **Secret Access Key**

### Credentials in Web UI

1. Web UI → **Setup** page → select **Route 53**
2. **Access Key ID** / **Secret Access Key:** paste your credentials
3. Save

---

## GoDaddy

### Get API Credentials

1. Go to [GoDaddy Developer Portal](https://developer.godaddy.com/)
2. **My Apps** → **Create Application**
3. Create a **Production** key (an OTE/test key does not reach your real domains) and copy the
   **API Key** and **API Secret**

GoDaddy grants DNS API access only to accounts that meet its eligibility rules. In 2024 that meant
at least 10 domains or a Discount Domain Club plan; GoDaddy has since lowered it to one active
domain. If every call fails with `403 ACCESS_DENIED` ("Authenticated user is not allowed access"),
the account is not eligible: check with GoDaddy support.

### Credentials in Web UI

1. Web UI → **Setup** page → select **GoDaddy**
2. **API Key** / **API Secret:** paste your credentials
3. Save

---

## OVH

### Get API Credentials

1. Go to [OVH API Console](https://api.ovh.com/console/)
2. Create an application, request credentials for API access, approve the requests
3. Copy the tokens

### Credentials in Web UI

1. Web UI → **Setup** page → select **OVH**
2. **Application Key**, **Application Secret**, **Consumer Key:** paste your credentials
3. Save

---

## Gandi

### Get a Personal Access Token

1. Go to [Gandi Admin](https://admin.gandi.net/)
2. Create a **Personal Access Token** (PAT) for the organization that owns the domains
3. Give it permission to manage the domains' technical configuration (LiveDNS), limited to the
   domains the bot should handle, and copy it

Gandi deprecated its older API keys in favour of PATs in March 2025. The bot authenticates with
`Authorization: Bearer <token>`, which works only with a PAT.

### Credentials in Web UI

1. Web UI → **Setup** page → select **Gandi LiveDNS**
2. **Personal access token:** paste your token
3. Save

---

## DNS Made Easy

### Get API Credentials

1. DNS Made Easy account → **Settings** → **API Keys** → generate a new key
2. Copy the **API Key** and **Secret Key**

### Credentials in Web UI

1. Web UI → **Setup** page → select **DNS Made Easy**
2. **API Key** / **Secret Key:** paste your credentials
3. Save

---

## PowerDNS

### Get API Token

1. Enable the PowerDNS HTTP API (`api=yes`, `api-key=...`, `webserver=yes`) and note the key
2. Note your PowerDNS API URL (e.g. `https://powerdns.example.com:8081`). The bot adds `/api/v1`
   when you give only the server; `https://powerdns.example.com:8081/api/v1` works too

### Credentials in Web UI

1. Web UI → **Setup** page → select **PowerDNS**
2. **Endpoint URL** / **API key:** fill in your values
3. **Server ID:** leave `localhost` unless your PowerDNS uses another server id
4. Save

---

## Akamai Edge DNS

### Get Credentials

1. Akamai Control Center → **Identity & access** → create an API client with read-write access to
   the **Edge DNS** (Config DNS) API
2. Copy the EdgeGrid credentials: **host**, **client_token**, **client_secret**, **access_token**

### Credentials in Web UI

1. Web UI → **Setup** page → select **Akamai Edge DNS**
2. **Host**, **Client token**, **Client secret**, **Access token:** paste the matching values
   (host without `https://`, e.g. `akab-xxxx.luna.akamaiapis.net`)
3. Save

---

## TransIP

### Get API Credentials

TransIP authenticates with a key pair, and the bot keeps the private key in its own Key Vault and
signs with it there, so the key material never leaves the vault.

1. TransIP Control Panel → **Account** → **API** → turn the API on and **generate a key pair**.
   Leave "accept only IP addresses from the whitelist" off: the bot asks TransIP for tokens that
   work from any address, because a Function App's outbound IP addresses can change.
2. Save the private key as a PEM file and import it into the bot's Key Vault as an RSA key:

   ```bash
   az keyvault key import --vault-name <bot-key-vault> --name transip --pem-file transip.pem
   ```

3. Delete the local PEM file.

### Credentials in Web UI

1. Web UI → **Setup** page → select **TransIP**
2. **Customer name:** your TransIP login name
3. **Private key name:** the Key Vault key name from step 2 (`transip` above), not the key itself
4. Save

---

## United Domains

### Get API Credentials

1. Book the **DNS API** for your united-domains account (in your portfolio, or on the website)
2. DNS API configuration page → **Create new API key**. The key has the form `prefix.secret` and
   the secret is shown only once

The API allows 1,200 requests per hour per key, far more than certificate renewals need.

### Credentials in Web UI

1. Web UI → **Setup** page → select **United Domains**
2. **API key:** paste the whole key, `prefix.secret`
3. Save

---

## Regfish

### Get API Credentials

1. Regfish account → API settings → create an API key

### Credentials in Web UI

1. Web UI → **Setup** page → select **Regfish**
2. **API key:** paste your key
3. Save

---

## Ionos

### Get API Credentials

1. Sign in at the [IONOS developer portal](https://developer.hosting.ionos.com/) → **API keys** →
   create a key. You get a public prefix and a secret, shown only once

### Credentials in Web UI

1. Web UI → **Setup** page → select **IONOS**
2. **API key:** the prefix and secret joined by a dot, `prefix.secret`
3. Save

---

## Custom DNS (Webhook)

For custom DNS infrastructure not covered by a built-in provider. The bot sends an HTTP POST to
your webhook:

```http
POST https://your-dns-webhook.example.com/dns-challenge
Content-Type: application/json

{
  "action": "create",
  "zone": "example.com",
  "name": "_acme-challenge.example.com",
  "value": "validation-token-xyz123",
  "type": "TXT"
}
```

Your webhook must create/delete the TXT record as requested, handle both `create` and `delete`
actions, and return `200 OK` when complete.

### Credentials in Web UI

1. Web UI → **Setup** page → select **Custom DNS**
2. **Webhook URL:** your endpoint
3. **Webhook Secret:** (optional) HMAC secret for validation
4. Save

### Example Webhook (PowerShell)

```powershell
param(
  [Parameter(ValueFromBody = $true)]
  $body
)

$action = $body.action
$zone = $body.zone
$name = $body.name
$value = $body.value

if ($action -eq "create") {
  New-DnsServerResourceRecordTxt -Zone $zone -Name $name -String $value
} elseif ($action -eq "delete") {
  Remove-DnsServerResourceRecord -Zone $zone -Name $name -Force
}

return 200
```

## See Also

- [`azure-dns.md`](azure-dns.md) — Azure DNS / Azure Private DNS
- [`troubleshooting.md`](troubleshooting.md) — common issues
