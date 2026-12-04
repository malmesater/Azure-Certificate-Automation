# Feature: Certificate lifecycle (ACME issuance & renewal)

The core of the bot: issuing, renewing, and revoking ACME (Let's Encrypt by
default; any ACME v2 CA supported) certificates via the DNS-01 challenge, and
storing them in Azure Key Vault. Everything else in this repo (distribution,
Entra credential rotation, the web UI, notifications) exists to act on top
of, or alongside, the certificates this feature manages.

## What it does

1. **Issue** — request a brand-new certificate for one or more DNS names.
2. **Renew** — request a replacement certificate for an existing name set,
   shortly before the current one expires (or on demand).
3. **Revoke** — tell the ACME CA to revoke a previously-issued certificate.

All three are exposed from the web UI's **Certificates** page (see
[../web-ui/README.md](../web-ui/README.md)) and the underlying HTTP API
(`AddCertificate`, `RenewCertificate`, `RevokeCertificate`,
`GetCertificates`, `GetCertificateRenewals`).

## How it works

- **`AutoCert.Acme`** — a clean-room ACME v2 client library (JWS
  signing, account/order/challenge/finalize flow, CSR generation).
- **`CertificateIssuanceOrchestrator`** (Durable Functions, in
  `AutoCert.App/Functions/Orchestration/`) drives the ACME order
  end-to-end: create/reuse an ACME account, create an order for the
  requested DNS names, satisfy each `dns-01` challenge (see below), poll
  until the CA validates it, finalize with a CSR, download the chain, and
  store the resulting certificate + private key in the bot's Key Vault.
- **`DnsChallengeActivities`** creates/removes the `_acme-challenge` TXT
  record needed to prove domain control. Works against ~15 supported DNS
  providers, configured from the web UI's **Setup** page — some
  (`AzureDns`/`AzurePrivateDns`) use Azure RBAC (see
  [../../setup/dns-zones/README.md](../../setup/dns-zones/README.md)); the rest (Cloudflare, GoDaddy, Route
  53, ...) use an API key/token entered directly on the Setup page, with no
  Azure access implications.
- **`CertificateRenewalSchedulerOrchestrator`**, driven by the
  `RenewCertificates` timer function (daily, `0 0 0 * * *`), finds every
  certificate approaching expiry (via `CertificateQueryService`) and starts
  one scheduler instance per certificate — each one waits until the
  configured renew-before-expiry window, then re-runs the same issuance
  orchestration to get a fresh certificate under the existing name.
- After a successful issue/renew, `CertificateDistributionOrchestrator` (see
  [../distribution/README.md](../distribution/README.md)) is triggered to
  push the new certificate out to any registered distribution targets, and
  `WebhookActivities` sends a `Completed`/`Failed` notification (see
  [../notifications/README.md](../notifications/README.md)).

## Storage

Certificates (the full chain + private key) live in the bot's own Key Vault,
one Key Vault certificate object per registered certificate name. This is
also where `RotateEntraCredential`'s secret writes land for the unrelated
Entra feature — same vault, different object types (`certificates` vs.
`secrets`), no interaction between the two.

## Access this feature needs

The bot's own Key Vault access (Key Vault Certificates Officer, always
granted — see [../../setup/README.md](../../setup/README.md#always-granted-no-configuration-needed))
plus, per configured DNS provider, either Azure DNS Zone Contributor or a
provider API key — see
[../../setup/dns-zones/README.md](../../setup/dns-zones/README.md) for the
DNS-provider-specific notes.

## Code map

| Concern | Location |
| --- | --- |
| ACME v2 client | `src/AutoCert.Acme/` |
| Issuance/renewal orchestration | `src/AutoCert.App/Functions/Orchestration/CertificateIssuanceOrchestrator.cs`, `CertificateRenewalSchedulerOrchestrator.cs`, `AcmeOrderActivities.cs`, `CertificateActivities.cs`, `DnsChallengeActivities.cs` |
| Daily renewal sweep | `src/AutoCert.App/Functions/Timer/RenewCertificates.cs` |
| HTTP API | `src/AutoCert.App/Functions/Http/AddCertificate.cs`, `RenewCertificate.cs`, `RevokeCertificate.cs`, `GetCertificates.cs`, `GetCertificateRenewals.cs` |
| Web UI | `src/AutoCert.App/ClientApp/src/views/CertificatesView.vue` |
