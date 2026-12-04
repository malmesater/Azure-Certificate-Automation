# Security

How Azure Certificate Automation is meant to be secured: what it protects, who is trusted
where, and which control holds each boundary. This is the reference a reviewer reads *before*
auditing the code, and the document a change should be checked against when it touches
authentication, secrets, RBAC, or anything that runs on a target machine.

Found a vulnerability? Report it privately as described in [SECURITY.md](../../../SECURITY.md), not in a
public issue.

---

## What this system protects

The bot exists to hold private key material and the authority to change how traffic is trusted.
Ranked by what an attacker gains:

| Asset | Where it lives | What compromise means |
| --- | --- | --- |
| **TLS private keys** for every managed certificate | Azure Key Vault; copies land on each distribution target | Impersonate any of the organisation's HTTPS endpoints |
| **The ACME account key** | `autocert-state` blob container (`Acme/BlobAcmeStateStore.cs`) | Issue and **revoke** certificates for every validated domain |
| **DNS-01 write access** | `DNS Zone Contributor` on each registered zone | Prove domain control to any CA — issue certificates anywhere |
| **Entra ID application credentials** | Graph `Application.ReadWrite.OwnedBy`; new secrets mirrored to Key Vault | Take over the applications the bot rotates credentials for |
| **Distribution target write access** | Per-target RBAC across many resource groups | Push an attacker-supplied certificate onto production endpoints |
| **Run-command execution** on Arc machines and VMs | `Microsoft.HybridCompute` / `Microsoft.Compute` run commands | Code execution as root/SYSTEM on every managed web server |
| **Third-party provider credentials** | Function App application settings | Control of non-Azure DNS zones, SMTP, service desk |

The last two are the ones most easily under-rated. The bot is not "a certificate tool that also
touches some servers" — it holds a standing remote-execution primitive against every machine
registered to it, which is why input that reaches a run-command template is treated as
security-critical throughout.

---

## Trust boundaries

```
    Internet
        |                                        (1) HTTP API + web UI
        v
+-------------------------------+
|  Function App                 |   (2) the bot's managed identity
|  Functions/Http/*             |-------------------------------------> Key Vault
|  Functions/Timer/*            |                                       DNS zones
|  Functions/Orchestration/*    |                                       ARM targets
+-------------------------------+                                       Microsoft Graph
        |            |
        | (3)        | (4) ARM run commands
        v            v
   ACME CA      Arc machines / VMs  -- (5) --> agents/*.sh, agents/*.ps1 run as root/SYSTEM
   DNS provider APIs
   Webhook / SMTP / service desk
```

**(1) Internet → HTTP API.** The only boundary an unauthenticated attacker starts at. Every route
is declared `AuthorizationLevel.Anonymous`; the actual control is App Service Authentication in
front, plus each function's own `User.Identity.IsAuthenticated` and `AppRoleService` checks. See
[Authentication and authorization](#authentication-and-authorization).

**(2) Bot → Azure.** A managed identity holding, in aggregate, more privilege than any single
human operator: Key Vault Certificates Officer + Secrets Officer, DNS Zone Contributor per zone,
Website Contributor on itself, and per-target roles across many resource groups. Everything inside
the Function App runs with all of it — there is no separation between the ACME code path and the
distribution code path. Code execution in the app is equivalent to holding every grant.

**(3) Bot → external services.** ACME CAs, non-Azure DNS provider APIs, webhooks, SMTP, service
desk. All destinations are operator-configured, so this is an outbound boundary controlled by
whoever holds `Admin`.

**(4) Bot → target machines.** Certificate delivery to Arc machines and VMs is a run command: the
bot composes a script and Azure executes it as root/SYSTEM. **Anything that reaches a run-command
template is remote code execution on the target if it is not escaped.**

**(5) On-machine agents.** `agents/**` scripts run with full local privilege and handle unencrypted
PKCS#12 material on disk. They must assume the machine has other, less privileged local users.

---

## Authentication and authorization

**Authentication** is App Service Authentication ("Easy Auth", Entra ID provider), configured by
[`Deployment/infrastructure/bot/modules/easy_auth.bicep`](../../infrastructure/bot/modules/easy_auth.bicep). Easy Auth
validates the token and injects the `X-MS-CLIENT-PRINCIPAL` header;
`Infrastructure/EasyAuthClaimsPrincipalMiddleware.cs` decodes that header into `HttpContext.User`,
because the isolated Functions worker does not populate `User` on its own.

> **The header is the authentication.** Nothing downstream re-verifies a token. The middleware only
> trusts the header when `AppServiceAuthentication.IsEnabled` (`WEBSITE_AUTH_ENABLED`) is true —
> i.e. when Easy Auth is genuinely deployed in front of the app and therefore the thing actually
> overwriting any client-supplied value. Any change to this middleware is a change to
> the authentication boundary.

**Authorization** is five Entra app roles, shaped around job functions rather than one role per
action (reshaped from the original six, 2026-09-08), enforced in application code rather than by
Easy Auth, so a rejection carries a specific loggable reason:

| App role | Gates |
| --- | --- |
| `AutoCert.Reader` | View-only access to certificates, distribution targets, Entra ID credential targets, DNS zones, and settings |
| `AutoCert.CertificateContributor` | Create a certificate, trigger a renewal, redistribute, **and revoke** |
| `AutoCert.DistributionContributor` | Create/update/delete distribution targets, and create a certificate/trigger a renewal — but **not** revoke |
| `AutoCert.EntraIDContributor` | Register and rotate Entra ID credential targets, plus view-only access to certificates |
| `AutoCert.Admin` | Full access to everything, including the bot's own configuration |

A sixth, disabled `AutoCert.RevokeCertificate` role also exists in the manifest — retired
(merged into `CertificateContributor`), kept only because Entra rejects deleting a role with live
assignments; the app no longer checks for it and it must never be newly assigned.

Two properties of this model matter when reviewing a change:

- **`RequireAppRoles` is a master switch.** When false, every `Has…Role` check returns `true`
  regardless of claims (`Services/AppRoleService.cs`). Defaults to `true`; once Easy Auth
  is configured (in either deployment mode, see `Deployment/Pre-install.ps1`), it's set explicitly from that mode's own
  `authentication.requireAppRoles` setting.
- **Reader is additive, not a second gate.** A manage/write role's holder already needs to see the
  resource it manages, so every GET endpoint accepts `Reader` *or* the role that manages that
  resource (`AppRoleService.CanRead*`); `EntraIDContributor` additionally grants
  certificate read with no certificate write capability at all. `GET /api/operations/{instanceId}`
  is gated the same way (`CanReadOperations`), but only by role — any holder of `Reader`,
  `CertificateContributor`, `DistributionContributor`, `EntraIDContributor` or `Admin` can poll
  *any* instance ID, not just their own — there is no per-instance ownership check.
- **Scope narrows a role, on two resource types only.** Distribution targets and
  Entra credential targets may carry an optional `Scope` string. `AppRoleService.CanAccessScope`
  resolves the caller's own scopes from `"groups"` claims (via the Settings page's configured
  scope-group mappings — `AutoCertOptions.ScopeGroups`) and is checked *in addition to* the
  role check above, never instead of it. It is inert (always returns `true`) until at least one
  scope group is configured, so a zero-config deployment behaves exactly as before this existed.
  Certificates, renewals, and DNS zones are deliberately not scoped. The web UI's Scope field is a
  dropdown of the caller's own scopes (`assignableScopes` on `GET /api/me`, which the add/update
  endpoints also enforce). With none available it stays disabled, so nobody can tag a target with
  a scope that no group maps to.

---

## Secret handling

| Secret | At rest | Notes |
| --- | --- | --- |
| Managed certificates + private keys | Key Vault | Never returned by the HTTP API |
| ACME account key | Blob storage, plain JSON | `Acme/BlobAcmeStateStore.cs` |
| Rotated Entra client secrets | Key Vault, as `entra-{appId}` | Never logged, returned, or stored on the rotation result |
| DNS provider keys, SMTP/service-desk passwords, ACME EAB HMAC keys | Function App application settings, in clear | Readable by anyone who can read the Function App's configuration |
| Storage account key (standard path only) | Function App application settings, in clear | Enterprise mode uses the managed identity instead, with shared keys disabled |
| PFX transport passwords (App Gateway, APIM, Container Apps) | Generated per-distribution, in memory | `RandomNumberGenerator.GetBytes(32)`; never persisted by the bot |

Two rules the codebase already follows and that a change must not break:

1. **The settings read API never echoes a secret.** `AppSettingsService.Snapshot.cs` returns `null`
   for every `IsSecret` field and a separate `…Configured` boolean. A new secret-bearing setting
   must be marked `IsSecret` in its `DnsProviderDescriptor`/settings model, or it will be
   disclosed.
2. **No secret appears in a log message.** All logging goes through source-generated
   `LoggerMessage` templates; none of them carries key material, and none should.

---

## Deployment modes

The two modes share the same Easy Auth mechanism — they differ
in whether it's mandatory, and in network isolation.

| | Standard (`Deploy.ps1`) | Enterprise (`Deploy.ps1 -Enterprise`) |
| --- | --- | --- |
| App Service Authentication | Optional, opt-in — `default.settings.json`'s `authentication.clientId` left empty (the shipped default) skips it entirely | **Mandatory** — `Deploy.ps1 -Enterprise` validation fails until `enterprise.authentication.tenantId`/`.clientId` are filled in |
| Easy Auth config, when enabled | Identical either way: Entra ID provider, `requireAuthentication: true`, `unauthenticatedClientAction: 'AllowAnonymous'` (platform lets every request through; the app itself returns `401`/`403` — see [`Deployment/infrastructure/bot/modules/easy_auth.bicep`](../../infrastructure/bot/modules/easy_auth.bicep)'s comment) | Same |
| `RequireAppRoles` | `true` (default), from whichever mode's `authentication.requireAppRoles` | Same field, `enterprise.authentication.requireAppRoles` |
| Function App inbound | Public | `publicNetworkAccess: 'Disabled'`, private endpoint |
| Function App outbound | Platform default | VNet-integrated, optionally all traffic routed |
| Key Vault | Public network, RBAC only | Private endpoint, `defaultAction: 'Deny'`, soft-delete + purge protection |
| Storage | Public network, shared keys enabled | Private endpoint, `allowSharedKeyAccess: false`, managed identity |
| Storage auth from the app | Connection string with account key | Managed identity |
| Diagnostics | App Insights + Log Analytics | Plus platform-owned workspace, saved queries, alerts |

Constants across both: `httpsOnly: true`, `minTlsVersion: '1.2'`, `allowBlobPublicAccess: false`,
`supportsHttpsTrafficOnly: true`, `minimumTlsVersion: 'TLS1_2'`, Key Vault RBAC authorization,
containers with `publicAccess: 'None'`, and CORS restricted to `https://portal.azure.com`.

> **A standard deployment left with `authentication.clientId` empty has no authentication boundary
> in front of its API at all.** Without Easy Auth the API is fully closed (every request gets `401` from the app's own
> checks) rather than forgeable — but there is still no identity provider validating anyone. Treat
> that as a lab or single-operator posture, not a production one, until Easy Auth is
> [enabled](../getting-started/azure-setup.md#web-gui-rbac) — exactly the same setup Enterprise
> mode requires unconditionally.

---

## Rules for contributors

These are the ones that have actually gone wrong. [CONTRIBUTING.md](../../../CONTRIBUTING.md) covers general
conventions; these are the security-specific ones.

1. **Never interpolate a value into a script that will run on a target machine.** Base64-encode it
   and decode on the far side, the way `RunCommandScripts.Build*WrapperScript` already does for
   the script body. Textual token substitution into a quoted shell/PowerShell string is code
   execution, not string formatting.
2. **Validate at the registry boundary, not at the point of use.**
   `DistributionRegistrationService.Validate` is the single place a target's fields are checked;
   a distributor that assumes a field is well-formed has to be able to point at the rule that
   makes it so.
3. **A new HTTP endpoint needs all three checks**: `IsAuthenticationEnabled`, then
   `User.Identity?.IsAuthenticated`, *and* an `AppRoleService` role appropriate to what it does
   (skipping `IsAuthenticationEnabled` reopens the forged-header path on a standard
   deployment). Copy an existing endpoint of the same shape.
4. **A new secret-bearing setting must be marked `IsSecret`**, or the settings API will return it.
5. **Grant the narrowest role that works, and say why in the module.** Where no built-in role fits,
   write a custom one — `aks_secretproviderclass_role_definition.bicep` is the pattern.
6. **Agent scripts assume a hostile local user.** `umask 077`, `mktemp` rather than a fixed
   `/tmp` path, and no private key written before its permissions are set.
7. **Use `Infrastructure/AzureEnvironment.cs` for Azure hostnames**, never a literal
   `*.vault.azure.net` / `*.blob.core.windows.net`.
