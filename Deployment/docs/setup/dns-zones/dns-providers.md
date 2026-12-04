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

**Alternative (not recommended):** a Global API Key also works instead of a token (less secure) —
Cloudflare Dashboard → **API Tokens** → **View Global API Key**.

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
      "Action": "route53:ChangeResourceRecordSets",
      "Resource": "arn:aws:route53:::hostedzone/*"
    }
  ]
}
```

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
3. Copy the **API Key** and **API Secret**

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

### Get API Key

1. Go to [Gandi Admin](https://admin.gandi.net/)
2. **Account** → **API keys** → generate a new key

### Credentials in Web UI

1. Web UI → **Setup** page → select **Gandi Live DNS**
2. **API Key:** paste your key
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

1. Configure PowerDNS API access and generate a token
2. Note your PowerDNS API URL (e.g. `https://powerdns.example.com:8081`)

### Credentials in Web UI

1. Web UI → **Setup** page → select **PowerDNS**
2. **API URL** / **API Token:** fill in your values
3. Save

---

## Akamai Edge DNS

### Get Credentials

1. Akamai Luna Control Center → API credentials management
2. Generate credentials for the DNS API and copy the client ID/secret

### Credentials in Web UI

1. Web UI → **Setup** page → select **Akamai Edge DNS**
2. Fill in the Akamai-specific fields
3. Save

---

## TransIP

### Get API Credentials

1. TransIP Control Panel → **Settings** → **API** → generate an API key/token

### Credentials in Web UI

1. Web UI → **Setup** page → select **TransIP**
2. **API Token:** paste your token
3. Save

---

## United Domains

### Get API Credentials

1. United Domains account → API management → generate credentials

### Credentials in Web UI

1. Web UI → **Setup** page → select **United Domains**
2. **API Key** / **API Token:** paste your credentials
3. Save

---

## Regfish

### Get API Credentials

1. Regfish account → API settings → generate an API token

### Credentials in Web UI

1. Web UI → **Setup** page → select **Regfish**
2. **API Token:** paste your token
3. Save

---

## Ionos

### Get API Credentials

1. Ionos account → account settings → **API** → generate credentials

### Credentials in Web UI

1. Web UI → **Setup** page → select **Ionos**
2. **API Key** / **API Secret:** paste your credentials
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
