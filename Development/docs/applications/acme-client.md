# ACME Client Application

Complete reference for the ACME certificate issuance and renewal engine.

## Overview

The ACME Client is responsible for:
- **Issuing** new TLS certificates from an ACME Certificate Authority (default: Let's Encrypt)
- **Renewing** certificates before expiry
- **Revoking** certificates when no longer needed
- **Validating** domain ownership via DNS-01 challenges
- **Storing** certificates securely in Azure Key Vault

## Supported Certificate Authorities

Any ACME v2 (RFC 8555) directory endpoint is supported. Preset options in the Settings
page:

| CA | Endpoint | EAB required? |
|---|---|---|
| **Let's Encrypt Production** | `https://acme-v02.api.letsencrypt.org/directory` | No |
| **Let's Encrypt Staging** | `https://acme-staging-v02.api.letsencrypt.org/directory` | No |
| **GlobalSign Atlas** | `https://emea.acme.atlas.globalsign.com/directory` | Yes |
| **Google Trust Services** | `https://dv.acme-v02.api.pki.goog/directory` | Yes |
| **SSL.com (ECC)** | `https://acme.ssl.com/sslcom-dv-ecc` | Yes |
| **SSL.com (RSA)** | `https://acme.ssl.com/sslcom-dv-rsa` | Yes |
| **ZeroSSL** | `https://acme.zerossl.com/v2/DV90` | Yes |
| **DigiCert** | `https://acme.digicert.com/v2/acme/directory` | Yes |
| **Telia CA-Service** | `https://acme.trust.telia.com/directory` | Yes, one account per certificate product |
| **Telia CA-Service — staging** | `https://pp-acme.trust.telia.com/directory` | Yes, separate from production |
| **Any other ACME v2 CA** (BuyPass Go, etc.) | Custom endpoint | Depends on the CA — enable EAB if required |

The DigiCert endpoint above was confirmed against DigiCert's own developer API docs (the EAB
External Account Binding endpoint's response example returns this exact `acme_directory_url`) —
not yet exercised end-to-end (account creation, order, DNS-01 challenge, issuance) against a live
DigiCert account. DigiCert's newer Trust Lifecycle Manager / DigiCert ONE product line uses a
different, region-specific directory URL (`https://one.<region>.digicert.com/mpki/api/v1/acme/v2/directory`)
— that's a separate product from CertCentral public certificates and not what this preset targets.

Telia CA-Service issues one ACME account per certificate product (see the notes below). Its
staging (pre-production) directory is available on request from Telia PKI support and has its own
EAB credentials, not shared with production.

Notes for commercial CAs that issue **one ACME account per certificate product**, such as Telia
CA-Service:

- **Each product gets its own EAB Key ID/HMAC pair.** Some CAs issue distinct credentials for
  e.g. **RSA DV**, **RSA OV** and **EC DV** certificates — each pair is only valid for its own
  product, and using the wrong one fails with an otherwise-opaque CA error such as
  `AcmeProtocolException: Customer identifier does not exist` (see
  [Troubleshooting](../../../Deployment/docs/troubleshooting/README.md)). Configure one entry per product under
  Settings → ACME Client → ACME accounts — e.g. "RSA DV", "RSA OV", "EC DV" — each with its
  matching Key ID/HMAC pair, and pick the right one per certificate in the "Add Certificate"
  dialog's Advanced settings (the account picker only appears once more than one account is
  configured).
- **Client authentication (mTLS) products** that some CA portals also list are unrelated to what
  this bot manages (TLS server certificates). Do not configure them as an ACME account here.
- **Staging/pre-production endpoints** usually have their own EAB Key ID/HMAC pairs, not shared
  with production — configure them as their own ACME account(s) (e.g. "RSA DV — Staging") with
  the staging directory URL as a custom endpoint, rather than reusing a production account's
  credentials against it.
- **Account contact** (the bot's `Contacts` setting) and **terms-of-service acceptance** are
  handled the same way for every ACME v2 CA — no CA-specific step beyond the standard `Contacts`
  + ACME account fields on the Settings page.
- If the CA doesn't specify an EAB HMAC algorithm, the bot's `HS256` default is the ACME
  ecosystem's common default.

For CAs not in the preset list, pick "Custom endpoint" on the Settings page and enter the
CA's ACME directory URL directly.

### External Account Binding (EAB) and multiple ACME accounts

Some CAs (all the "Yes" rows above, plus most commercial CAs used via a custom endpoint)
require [External Account Binding](https://datatracker.ietf.org/doc/html/rfc8555#section-7.3.4)
to link the ACME account(s) created by the bot to an existing account/subscription with
that CA. Most CAs only ever need one account. Some (see below) require a
separate account — and thus a separate EAB Key ID/HMAC pair — per certificate product.

The Settings page has an "ACME accounts" list. Each entry has:

- **Name** — a free-form label shown in the UI (e.g. "RSA OV").
- **Key ID** — the EAB key identifier issued by the CA for this account.
- **HMAC key** — the EAB HMAC secret issued by the CA. Left blank on save, the existing
  key is kept (it is never echoed back to the browser).
- **HMAC algorithm** — `HS256` (default), `HS384`, or `HS512`, as required by the CA.
- **Default** — whether certificates that don't explicitly pick an account use this one.
  Only one account can be default at a time.

Certificates only show an account picker (in "Add Certificate" → Advanced settings) once
more than one account is configured — a single-account deployment (the common case) sees
no extra UI at all. A certificate's chosen account is remembered on the certificate itself,
so renewals and revocations automatically reuse the same account without asking again.

If EAB is required by the selected CA but no account is configured, certificate issuance
fails with a clear error at account-creation time (`AcmeClientFactory` checks the ACME
directory's `externalAccountRequired` metadata) rather than silently succeeding with an
account the CA will reject.

## How Certificate Issuance Works

### Step-by-Step Flow

```
1. User requests new certificate (via Web UI / API)
   ↓
2. ACME Client creates ACME account (or reuses existing)
   ↓
3. Submits order to ACME CA with DNS names
   ↓
4. ACME CA returns authorization challenges
   ↓
5. DNS Challenge Provider creates _acme-challenge TXT record
   ↓
6. ACME CA validates domain control via DNS lookup
   ↓
7. Challenge marked complete
   ↓
8. ACME Client submits Certificate Signing Request (CSR)
   ↓
9. ACME CA issues certificate
   ↓
10. Certificate downloaded and stored in Key Vault
    ↓
11. Distribution Engine triggered (if targets registered)
```

### Code Components

| Component | Location | Role |
|---|---|---|
| **AcmeClient** | [`AcmeClient.cs`](../../src/AutoCert.Acme/AcmeClient.cs) | Main ACME protocol implementation |
| **AcmeAccountHandle** | [`AcmeAccountHandle.cs`](../../src/AutoCert.Acme/AcmeAccountHandle.cs) | ACME account management |
| **AcmeCertificateChain** | [`AcmeCertificateChain.cs`](../../src/AutoCert.Acme/AcmeCertificateChain.cs) | Certificate chain handling |
| **AcmeSigner** | [`AcmeSigner.cs`](../../src/AutoCert.Acme/AcmeSigner.cs) | JWS signing for ACME requests |
| **CertificateIssuanceOrchestrator** | [`Orchestration/CertificateIssuanceOrchestrator.cs`](../../src/AutoCert.App/Functions/Orchestration/CertificateIssuanceOrchestrator.cs) | Durable Functions orchestration |

## Certificate Renewal Scheduling

### How Renewals Work

The bot **automatically renews** certificates before expiry using the renewal schedule:

```
Daily (0 0 0 UTC):
  ┌─ RenewCertificates timer function
  └─ Finds all certificates expiring within N days
     └─ Creates renewal orchestration for each
        └─ Waits until renewal window
           └─ Issues new certificate (same as issuance)
              └─ Triggers distribution
                 └─ Sends notification
```

### Renewal Window

**Default:** Renew 30 days before expiry

**Configuration:**
```json
{
  "AutoCert__CertificateRenewal__RenewBeforeDays": 30
}
```

Change in Settings page or via app settings.

### Example Timeline

```
Certificate issued: 2026-08-03
Expires: 2027-08-03
Renewal window: 30 days before = 2027-07-04

2026-12-01: Daily check - 247 days until expiry, no renewal yet
2027-07-03: Daily check - 1 day until renewal window, still waiting
2027-07-04: Daily check - In renewal window, trigger renewal
            ↓
            New certificate issued
            Pushed to all distribution targets
            Notification sent (Slack/Teams/etc.)
```

## DNS-01 Challenge

### How Domain Validation Works

The bot proves you own a domain using a DNS TXT record:

```
1. ACME CA sends challenge:
   "Create TXT record _acme-challenge.example.com with value: xyz123abc"

2. Bot's DNS Challenge Provider creates the TXT record
   
3. ACME CA queries DNS for the record
   
4. If found, domain ownership verified
   ✅ Challenge marked complete

5. DNS Challenge Provider deletes the TXT record
```

### DNS Providers Supported

The bot supports ~15 DNS providers for creating `_acme-challenge` records:

- **Azure DNS** (recommended if you use Azure)
- **Azure Private DNS**
- **Cloudflare**
- **Route 53** (AWS)
- **GoDaddy**
- **Gandi Live DNS**
- **OVH**
- **PowerDNS**
- **DNS Made Easy**
- **Akamai Edge DNS**
- **TransIP**
- **United Domains**
- **Regfish**
- **Ionos**
- **Custom DNS** (webhook-based)

**See:** [DNS Zones & Providers](../../../Deployment/docs/setup/dns-zones/README.md) for credentials and setup.

## Certificate Storage

### Where Certificates Live

Certificates are stored in **Azure Key Vault** as secrets:

```
Key Vault: contoso-kv-autocert-sc-01-p
  ├─ autocert-mydomain-com-cert
  │  └─ Contains: Private key + full certificate chain (PEM format)
  │
  └─ autocert-wildcard-mydomain-com-cert
     └─ Contains: Private key + full certificate chain (PEM format)
```

### Naming Convention

```
autocert-<domain-slug>-cert
```

Example:
- `autocert-example-com-cert` for `example.com`
- `autocert-wildcard-example-com-cert` for `*.example.com`

### Access Control

The bot's managed identity has permissions:
- **Key Vault Certificates Officer** — read/write certificates
- **Key Vault Secrets Officer** — read/write secrets (for cert storage)

See [Setup Guides](../../../Deployment/docs/setup/README.md) for the always-granted Key Vault roles.

## Certificate Revocation

### When You Might Revoke

- Domain no longer in use
- Suspected compromise
- Testing / cleanup

### How Revocation Works

```
1. User clicks "Revoke" on Certificates page
   ↓
2. ACME Client retrieves certificate from Key Vault
   ↓
3. Sends revocation request to ACME CA with certificate + signature
   ↓
4. ACME CA marks certificate as revoked
   ↓
5. Certificate removed from Key Vault
   ↓
6. Notification sent
```

⚠️ **Important:** Revocation tells the ACME CA the certificate is no longer valid, but doesn't automatically remove it from servers. You must:
1. Remove the certificate from distribution targets (via Automation page)
2. Deploy new certificates to replace it

## Troubleshooting

### Certificate Issuance Fails

**Symptoms:** "Status: Failed" on Certificates page

**Common causes & solutions:**

| Error | Cause | Solution |
|-------|-------|----------|
| `Invalid DNS record` | DNS TXT record not created | Check DNS provider credentials on Setup page |
| `Domain validation timeout` | ACME CA couldn't find DNS record | Wait a few minutes (DNS propagation delay) |
| `Rate limited` | Too many requests to ACME CA | Use staging endpoint for testing; production has strict rate limits |
| `Invalid domain` | Typo or domain doesn't exist | Verify domain is correct and resolvable |
| `ACME server error` | Temporary ACME CA issue | Retry after a few minutes |
| `Customer identifier does not exist` (`AcmeProtocolException`, surfaced generically as "An error occurred while processing your request.") | The certificate is using an ACME account/EAB pair the CA doesn't recognize for the requested product — e.g. an RSA DV certificate pointed at the RSA OV account's credentials | Check which ACME account the certificate is configured to use (Add/Edit Certificate → Advanced settings) and confirm it matches the certificate product's Key ID/HMAC pair under Settings → ACME Client → ACME accounts. Find the real error in Application Insights — see [Troubleshooting → Check Application Insights Logs](../../../Deployment/docs/troubleshooting/README.md#check-application-insights-logs) |

### Can't Create DNS Records

**Symptoms:** Issuance fails with "permission denied" or "unauthorized"

**Solution:**
1. Verify DNS provider credentials on Setup page
2. Verify bot has RBAC access (for Azure DNS):
   ```powershell
   # Get bot's principal ID
   az functionapp identity show --name <app-name> --resource-group <rg> --query principalId -o tsv
   
   # Check role assignments
   az role assignment list --scope <dns-zone-resource-id> --query "[].principalName"
   ```

### Certificate Isn't Renewing

**Symptoms:** Certificate expires without renewal

**Solution:**
1. Check renewal window setting: Setup page → Renewal window
2. Check logs in Application Insights
3. Verify bot has access to Key Vault
4. Check `RenewCertificates` timer function is enabled

## API Reference

### Issue Certificate

```http
POST /api/certificates
Content-Type: application/json

{
  "dnsNames": ["example.com", "www.example.com", "*.api.example.com"]
}
```

### Renew Certificate

```http
POST /api/certificates/{certificateId}/renew
```

### Revoke Certificate

```http
DELETE /api/certificates/{certificateId}
```

### Get Certificates

```http
GET /api/certificates
```

Returns list of all issued certificates with status and expiry dates.

### Get Certificate Renewals

```http
GET /api/certificates/renewals
```

Returns upcoming renewal schedules.

## See Also

- [Getting Started](../../../Deployment/docs/getting-started/README.md) — Certificate issuance walkthrough
- [Features — Certificate Lifecycle](../../../Deployment/docs/features/certificate-lifecycle/README.md) — Technical deep dive
- [DNS Zones & Providers](../../../Deployment/docs/setup/dns-zones/README.md) — Credential setup
- [Troubleshooting](../../../Deployment/docs/troubleshooting/README.md) — Common issues
