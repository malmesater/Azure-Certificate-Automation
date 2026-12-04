# Governance — Enterprise Mode

Where this deployment fits in an Enterprise-Scale landing zone,
the policy assignments it's expected to comply with, a Well-Architected Framework pillar-by-pillar
mapping, and the local `what-if` + PSRule-for-Azure verification gate — including real findings
from actually running it against this repo's templates, not just a description of how it would
work.

## Table of contents

1. [Management-group placement](#management-group-placement)
2. [Policy assignments this deployment is expected to comply with](#policy-assignments-this-deployment-is-expected-to-comply-with)
3. [WAF pillar mapping](#waf-pillar-mapping)
4. [The what-if + PSRule verification gate](#the-what-if--psrule-verification-gate)
5. [Known open findings](#known-open-findings)

---

## Management-group placement

In the standard [Enterprise-Scale reference
architecture](https://github.com/Azure/Enterprise-Scale/wiki/What-is-Enterprise-Scale), this bot
belongs under **`Landing Zones` → `Corp`**, not `Online`:

- It has no public-facing ingress once `-Enterprise` is on — `publicNetworkAccess: 'Disabled'`
  everywhere, reachable only over the private endpoint (`network.integrationSubnetName`/
  `privateEndpointSubnetName`). That rules out `Online` (internet-facing workloads).
- It makes outbound calls to internal/corporate-adjacent services (the platform's Log Analytics
  workspace, Key Vault, and — depending on the DNS provider — a corporate DNS zone) as well as
  external ones (the ACME CA, Microsoft Graph, a DNS provider's API) — the latter routed through
  the hub firewall via `vnetRouteAllEnabled`, exactly the `Corp` connectivity pattern.
- It is not a shared platform service every landing zone depends on, so it does not belong under
  `Platform` either — it is a single workload, deployed per Corp landing zone (subscription) that
  needs it.

`createResourceGroups: false` (see `Deployment/Deploy.ps1 -Enterprise`'s own guidance, which now warns
if this is left `true`) follows directly from this placement: a Corp landing zone subscription is
vended to the application team by the platform team, usually already carrying baseline resource
groups and policy assignments — this deployment should reference that subscription, not attempt to
provision its own resource group inside it.

For a true hub-and-spoke split — compute deployed fresh into the Corp landing zone's own spoke
subscription/resource group, while Key Vault/Storage/Log Analytics attach to resources centralised
in a hub or platform subscription — `Deployment/settings/default.settings.json`'s `placement` block
lets each of those four pieces resolve an independent `resourceGroup`/`subscriptionId`/
`createResourceGroup`, instead of `createResourceGroups` being a single all-or-nothing flag for the
whole deployment. `Deployment/Deploy.ps1`'s guidance above now warns per-component when
`-Enterprise` is on and a component resolves to `createResourceGroup: true`, and its preflight
checks confirm any component left at `createResourceGroup: false` already exists before deploying.
See [`docs/reference/configuration.md`](../../reference/configuration.md#deploysettingsdefaultsettingsjson)
for the full field reference.

## Policy assignments this deployment is expected to comply with

Azure Landing Zones ships a default policy initiative set assigned at the `Landing Zones`
management group. The ones most likely to interact with this bot, and how `-Enterprise` addresses
each:

| Policy (ALZ default initiative) | What it checks | This deployment |
| --- | --- | --- |
| Deny public IP on NIC / require private endpoints | No public IPs, private connectivity preferred | `publicNetworkAccess: 'Disabled'` + 5 private endpoints on every data-plane surface |
| Deny storage account public network access | `publicNetworkAccess` on storage | `Disabled`, `networkAcls.defaultAction: 'Deny'` |
| Require Key Vault to disable public network access | Same, for Key Vault | `publicNetworkAccess: 'Disabled'` (vaults this deployment creates only) |
| Require Key Vault soft delete / purge protection | `enableSoftDelete`, `enablePurgeProtection` | Both — soft delete always on, purge protection from `dataProtection.enablePurgeProtection` (default `true`) |
| Require diagnostic settings to Log Analytics | Every resource sends logs somewhere | `modules/diagnostic_settings.bicep`, six resources, `categoryGroup: 'allLogs'` |
| Require HTTPS-only storage / minimum TLS version | `supportsHttpsTrafficOnly`, `minimumTlsVersion` | Both set on every path, not just Enterprise |
| Deny storage account shared key access | `allowSharedKeyAccess` | `false` — the whole point of the user-assigned-identity design |
| Require resource tags | Mandatory tag keys present | **Not enforced by this deployment** — `tagsByResource`/`resourceGroupTags` are caller-supplied parameters; this deployment applies whatever it's given but doesn't mandate specific keys itself. If your policy initiative requires specific tag keys, supply them via those parameters |

This table describes what the *deployment* does; actual policy **compliance** still depends on the
specific initiative your management group assigns; some ALZ policies are `Audit` rather than
`Deny` by default and some organisations customise the built-in set. Treat this as a starting
point for a real compliance review, not a substitute for one.

## WAF pillar mapping

| Pillar | What this deployment does |
| --- | --- |
| **Reliability** | Zone-redundant storage (`dataProtection.storageSku`, default `Standard_ZRS`); Key Vault soft delete + purge protection; blob versioning + soft delete (container- and blob-level) on the state container; documented RTO/RPO and a redeploy runbook — [disaster-recovery.md](disaster-recovery.md). Explicitly NOT covered: region-level DR (see that document's "What this does NOT cover") |
| **Security** | Private endpoints + `publicNetworkAccess: 'Disabled'` everywhere; no storage shared keys; Easy Auth + app-role authorization in front of the API; Key Vault `AuditEvent` logs (via `allLogs`) to the platform workspace; egress restricted to the platform firewall's allowlist ([firewall-allowlist.md](firewall-allowlist.md)) |
| **Cost Optimization** | Flex Consumption (`FC1`) — pay for actual executions, not a reserved instance count; no dedicated Recovery Services vault or premium networking beyond what private endpoints require. Zone-redundant storage and Key Vault Premium are real, deliberate cost/resilience trade-offs — `dataProtection.storageSku`/`keyVaultSku` can be set to the cheaper option if the resilience isn't needed |
| **Operational Excellence** | Centralised diagnostics into a platform-owned workspace; four alert rules ([alerts.bicep](../../../infrastructure/bot/modules/alerts.bicep)) routed to an action group; `Deploy.ps1 -Enterprise`'s fail-fast validation (every missing/invalid setting reported at once, before any Azure call); this governance document and its PSRule gate |
| **Performance Efficiency** | `maximumInstanceCount`/`instanceMemoryMB` capacity knobs — see [disaster-recovery.md](disaster-recovery.md#capacity-knobs). Flex Consumption scales automatically; no explicit performance tuning beyond those two hardcoded values exists today |

## The what-if + PSRule verification gate

Two independent checks, run locally before a real deployment (they are not part of CI):

**1. `az deployment sub what-if`** — the same tool every Enterprise-mode change has used to prove its
change is additive. Catches resource-shape drift and, on the standard (non-`-Enterprise`) path,
proves a change is genuinely opt-in.

```powershell
az deployment sub what-if --location <region> --template-file Deployment/infrastructure/main.bicep --parameters Deployment/settings/main.parameters.json
```

**2. PSRule for Azure** — a static ruleset (Well-Architected-aligned) that checks the *content* of
what would be deployed, not just what changed. `what-if` tells you a change is additive; PSRule
tells you whether the result is actually well-configured.

```powershell
Install-Module -Name PSRule.Rules.Azure -Scope CurrentUser

# PSRule shells out to the Bicep CLI to expand templates with real parameter values. If it can't
# find one on PATH, point it at the one the Azure CLI already bundles:
$env:PSRULE_AZURE_BICEP_PATH = (Join-Path $env:USERPROFILE '.azure\bin\bicep.exe')

# Export-AzRuleTemplateData needs an ALREADY-COMPILED ARM template (az bicep build's output), not
# raw .bicep source — pointing -TemplateFile at a .bicep file fails with a confusing
# "Error parsing boolean value" JSON-parsing error, because it tries to read the Bicep source
# itself as if it were the compiled JSON.
az bicep build --file Deployment/infrastructure/main.bicep --outfile Deployment/infrastructure/main.json

$objects = Export-AzRuleTemplateData -TemplateFile Deployment/infrastructure/main.json -ParameterFile Deployment/settings/main.parameters.json -PassThru
$objects | Invoke-PSRule -Module PSRule.Rules.Azure -Outcome Fail
```

### What was actually found, running this against this repo's real templates

Run in this session against `Deployment/infrastructure/main.json` with the real dev `main.parameters.json` (standard
path) and a fabricated-but-realistic Enterprise parameters file (same fabricated
VNet/subnet/DNS-zone references pattern every other step's Enterprise `what-if` has used, since
real Enterprise-Scale infrastructure has not been provisioned for this bot):

| Rule | Standard path | Enterprise path | What it means |
| --- | --- | --- | --- |
| `Azure.Storage.SoftDelete` | Fail | **Pass** | Closed |
| `Azure.Storage.ContainerSoftDelete` | Fail | **Pass** | Closed by this step (20.8) — found by this exact PSRule run, fixed before the step was called done, see [Known open findings](#known-open-findings) |
| `Azure.Storage.Firewall` | Fail | **Pass** | Closed |
| `Azure.Storage.LocalAuth` | Fail | **Pass** | Closed |
| `Azure.KeyVault.SoftDelete` | Fail | **Pass** | Closed |
| `Azure.KeyVault.Firewall` | Fail | **Pass** | Closed |
| `Azure.AppService.HTTP2` | Fail | **Pass** | Closed by this step (20.8) — same as `ContainerSoftDelete` above |
| `Azure.Storage.UseReplication` | Fail | Fail in this run | **Test-parameter artifact, not a real gap** — the fabricated Enterprise parameters file used `Standard_LRS` (matching the dev deployment's already-existing storage account, the same reason every prior step's Enterprise `what-if` used it) instead of the real default `Standard_ZRS`. A deployment using the real default clears this rule |
| `Azure.KeyVault.PurgeProtect` | Fail | Fail in this run | **Test-parameter artifact** — the fabricated parameters file set `enablePurgeProtection: false` to avoid the `-AcceptPurgeProtection` prompt during testing. A real deployment with the (default `true`) setting clears this rule |
| `Azure.KeyVault.Logs` | Fail | Fail in this run | **Likely a tooling limitation, not a real gap** — an earlier `what-if` run already confirmed the Key Vault's diagnostic setting is actually created with `categoryGroup: 'allLogs'` (which includes `AuditEvent`). PSRule's static template expansion most likely doesn't see it because it's deployed by a separate, cross-resource-group-scoped module (`modules/diagnostic_settings.bicep`, scoped to the vault's own resource group) rather than as a direct child resource in the same template scope PSRule is analysing. Not independently confirmed against a live deployment either way |
| `Azure.AppService.PlanInstanceCount` / `Azure.AppService.AvailabilityZone` | Fail | Fail | **Not applicable to this architecture** — these rules assume a traditional App Service Plan with an explicit instance count/zone configuration. This deployment uses Flex Consumption (`FC1`), which scales elastically and doesn't expose the same knobs these rules check for |
| `Azure.AppInsights.LocalAuth` | Fail | Fail | **Genuine, currently open** — disabling Application Insights local authentication needs the OpenTelemetry/Azure Monitor exporter in `Program.cs` to already authenticate with an Entra token rather than the connection string's instrumentation key; not verified that it does, so not changed blindly in this step. Left open rather than silently fixed under time pressure |
| `Azure.Resource.UseTags` | Fail (many resources) | Fail (many resources) | **Policy-dependent, not a product gap** — this deployment applies whatever `tagsByResource`/`resourceGroupTags` parameters it's given; the test runs supplied none. Set them to satisfy your organisation's tagging policy |

## Known open findings

Two gaps this exact PSRule run found were fixed in this step, before it was called done:
`Azure.Storage.ContainerSoftDelete` (container-level soft delete is a separate setting from the
blob-level one already enabled — easy to miss, since blob soft delete alone reads as
"soft delete is handled") and `Azure.AppService.HTTP2` (`http20Enabled` was never set either way).
Both are Enterprise-only, following the same `union()` discipline every other Enterprise-only
property change in `azuredeploy.bicep` uses, so the standard path's generated template is
unaffected — confirmed by `az deployment sub what-if` reporting the identical baseline drift every
prior step has already accounted for.

`Azure.AppInsights.LocalAuth` is the one finding left genuinely open — see the table above for why.
