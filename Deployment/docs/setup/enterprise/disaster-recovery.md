# Disaster Recovery — Enterprise Mode

What actually protects each piece of
this deployment's state, roughly how long recovery takes and how much you could lose, and the
runbook for redeploying after a resource group is lost or corrupted. Scoped to a single-region
disaster (a bad deploy, an accidentally deleted resource group, a corrupted table) — a full
region-level outage needs a paired-region redeploy, which is **not** built here and is reserved as
its own, bigger piece of future work.

## Table of contents

1. [What protects what](#what-protects-what)
2. [Redeploy runbook](#redeploy-runbook)
3. [Registry table backup and restore](#registry-table-backup-and-restore)
4. [Capacity knobs](#capacity-knobs)
5. [What this does NOT cover](#what-this-does-not-cover)

---

## What protects what

| Component | Protection | RPO | RTO | Notes |
| --- | --- | --- | --- | --- |
| Key Vault certificates/secrets | Soft delete (`softDeleteRetentionInDays`, default 90) + purge protection (`enablePurgeProtection`, default `true`) — both **Live** | ~0 — every version is retained, nothing is lost by an accidental delete | Minutes — `az keyvault secret recover` / `az keyvault certificate recover` on the deleted object | Purge protection is irreversible by design — see [Migrating an existing deployment](README.md#migrating-an-existing-deployment). A full point-in-time backup of a secret's *value* is also possible: `az keyvault secret backup --file <path>` / `az keyvault secret restore --file <path>` |
| Storage state container (`autocert-state` — ACME account keys, order state) | Blob versioning + soft delete (`isVersioningEnabled`, `deleteRetentionPolicy`), both **Live**, reusing `softDeleteRetentionInDays` | ~0 — every write creates a new version | Minutes — `az storage blob list --include d` to find a deleted blob's snapshot, or list versions and copy the wanted one back to the current version |
| Registry tables (`DistributionTargets`, `EntraCredentials`, `EntraDirectorySnapshot`) | **None native.** Confirmed directly against the ARM schema (`az bicep build` rejects `deleteRetentionPolicy` on `Microsoft.Storage/storageAccounts/tableServices` — Table Storage soft delete does not exist as a configurable property, unlike blobs/containers) | Since your last manual export — see [Registry table backup and restore](#registry-table-backup-and-restore) below. As good as your last backup, no better | Minutes to hours, depending on entity count and whether you're restoring by hand or scripting the loop | `DistributionTargets` is provisioned by Bicep (`registryTable`); `EntraCredentials`/`EntraDirectorySnapshot` are created lazily by the app on first use and hold registry/policy metadata (object IDs, rotation policy) — not secret *values*, those stay in Key Vault |
| Function App code and app settings | None needed — fully reproducible from source control + a published release package (GitHub Releases, or your own release storage) | N/A — it's redeployed, not restored | One `Deploy.ps1 -Enterprise` run (~10-20 minutes) | ACME endpoint/contacts and DNS provider configuration live in the app's own Settings page (App Configuration-backed), not Bicep parameters — see [Redeploy runbook](#redeploy-runbook) step 5 |
| Entra app registrations, role assignments, Graph admin consent | **None automatic.** `Deploy.ps1 -Enterprise` recreates infrastructure and *most* role assignments, but Graph admin consent and Owner membership on rotated Entra objects are always manual regardless | N/A | Hours — depends on how quickly a tenant admin is available | The single biggest manual-recovery risk in this whole list. Keep a record of exactly which app registrations/service principals this bot owns — `docs/setup/` |

## Redeploy runbook

Assumes the platform-owned prerequisites (VNet/subnets, Private DNS zones, Log Analytics
workspace, action group) survived whatever happened — those are never created by this deployment,
so redeploying does not recreate them. If one of *those* was lost, that is the platform team's own
recovery process, not this bot's.

1. **Confirm the prerequisites still exist and are reachable** — same checks as
   [Prerequisites](README.md#prerequisites) for a first-time deploy: the two subnets, the five
   Private DNS zones (if `privateDnsZones.mode` is `"existing"`), the Log Analytics workspace, and
   (if configured) the action group.
2. **Redeploy infrastructure:** `Deployment\Deploy.ps1 -Enterprise -AcceptPurgeProtection` (the flag is
   only needed if `dataProtection.enablePurgeProtection` is `true`, the default) against the same
   resource group name. If the resource group itself was deleted, `Deploy.ps1` recreates it
   (`createResourceGroups: true`, the default) and everything in this list.
3. **If the Function App's identity changed** (only possible if you're recovering onto a *new*
   resource group/identity rather than redeploying in place) — re-grant every role
   `docs/setup/` lists, re-consent the Microsoft Graph permissions, and re-add the bot as Owner
   on every Entra object it rotates. This is the step [What protects what](#what-protects-what)
   above calls out as having no automatic recovery.
4. **Redeploy the application code:** run `Deploy.ps1` again (with `release.source` `storage`,
   publish a release with `Development\Release.ps1` first if you don't already have one to reuse), or `Deployment\Update.ps1` if the infrastructure step
   above didn't need to touch the Function App's own resource.
5. **Reconfigure runtime settings from the web UI's Settings page** — ACME endpoint/contacts and
   DNS provider credentials are not Bicep parameters and are not restored by step 2. If you don't
   have a record of these, check `docs/setup/` and the DNS provider's own dashboard for what was
   configured.
6. **Restore registry tables if they were lost** — see
   [Registry table backup and restore](#registry-table-backup-and-restore) below. Skip this if only
   the Function App/infrastructure was affected and the storage account itself survived.
7. **Re-verify Easy Auth, app roles, and the Event Grid bridge** — the
   [Verifying](README.md#verifying) section's checks apply unchanged; run through them after any
   recovery, not just a first-time deploy.

Not rehearsed end-to-end against a live incident in this session — the steps above follow directly
from what `Deploy.ps1`/`azuredeploy.bicep` actually do (confirmed by reading them), but an untested
runbook is still an untested runbook. Treat step 3 (Entra/Graph recovery) as the step most likely
to take longer than expected the first time.

## Registry table backup and restore

No native mechanism protects these tables (see the table above) — this is a manual export/import
procedure, not something `Deploy.ps1` runs for you. A scheduled, automated version of this is
possible future work, once real usage shows how often it is actually needed.

```powershell
# Backup — run before any risky operation (a migration, an identity change, a manual data fix)
az storage entity query --account-name <storage-account-name> --table-name DistributionTargets --auth-mode login -o json > distribution-targets-backup.json
az storage entity query --account-name <storage-account-name> --table-name EntraCredentials --auth-mode login -o json > entra-credentials-backup.json
az storage entity query --account-name <storage-account-name> --table-name EntraDirectorySnapshot --auth-mode login -o json > entra-directory-snapshot-backup.json
```

```powershell
# Restore — re-inserts every entity from a backup file. Run against an EMPTY or already-recovered
# table; it does not delete anything first.
$backup = Get-Content distribution-targets-backup.json | ConvertFrom-Json
foreach ($entity in $backup.items) {
    $pairs = $entity.PSObject.Properties |
        Where-Object { $_.Name -notin @('etag') } |
        ForEach-Object { "$($_.Name)=$($_.Value)" }
    az storage entity insert --account-name <storage-account-name> --table-name DistributionTargets --auth-mode login --entity $pairs
}
```

**Not verified against a live table in this session** — `az storage entity query`'s exact JSON
field names (in particular whether `PartitionKey`/`RowKey` round-trip cleanly through
`--entity key=value` pairs on the way back in, and whether any field needs an explicit
`type@odata` suffix for correct restoration) have not been confirmed end-to-end. Test this against
a disposable table before relying on it during a real incident.

`EntraCredentials` holds registry/policy metadata (Graph object IDs, rotation-policy settings) —
not credential *values*, which stay in Key Vault — but treat the backup file with the same care as
any export containing object identifiers from your tenant: don't leave it somewhere world-readable,
delete it once the operation it was taken for is done.

## Capacity knobs

`azuredeploy.bicep`'s Function App resource hardcodes `maximumInstanceCount: 100` and
`instanceMemoryMB: 2048` under `functionAppConfig.scaleAndConcurrency` (Flex Consumption only —
these are not exposed as `Deploy.ps1`/settings-file parameters today). If throughput or memory
pressure becomes a real constraint, edit those two values directly in `azuredeploy.bicep` and
redeploy — Flex Consumption's own ceiling (per Microsoft's published limits: `instanceMemoryMB` up
to 4096, `maximumInstanceCount` up to 1000) is the next lever before anything more drastic. Worth
documenting here specifically because a resilience/capacity conversation with a platform team will
usually ask about this, and "hardcoded, edit the file" is a real, if unglamorous, answer.

**If that ceiling genuinely isn't enough, the next step is an Elastic Premium plan — a settings
choice, but still not an in-place upgrade of an already-deployed app.** `settings/default.settings.json`'s
`hostingPlan.type` selects between `"FlexConsumption"` (default) and `"ElasticPremium"`
(`hostingPlan.premiumSku`: `EP1`/`EP2`/`EP3`) — see `bot/types.bicep`'s `hostingPlanSettingsType`.
Flipping it switches `appServicePlan`'s SKU and `functionApp`'s resource shape (`functionAppConfig`
only applies on the Flex Consumption branch; the Elastic Premium branch uses `siteConfig.linuxFxVersion`
+ `alwaysOn` and declares its runtime via `FUNCTIONS_WORKER_RUNTIME`/`FUNCTIONS_EXTENSION_VERSION`
app settings instead — **not verified against a live deployment**, including whether Linux Elastic
Premium genuinely needs no Azure Files content share when deployed via zip/`WEBSITE_RUN_FROM_PACKAGE`
the way this app is; test in a disposable environment before relying on it). Because a Function App
is locked to its plan family at creation, this setting only takes effect on the **next deployment of
a Function App under that name** — Azure has no Portal/CLI/ARM operation that converts an existing
Flex Consumption app to Premium in place. Migrating an already-running bot still means provisioning
it under a *new* name/resource, redeploying the app package and settings onto it, cutting traffic
over, then decommissioning the old app — a migration project with its own runbook, not a redeploy.

## What this does NOT cover

- **Region-level disaster recovery.** ZRS storage (`dataProtection.storageSku`, **Live**)
  protects against an availability-zone failure *within* a region, not a full regional
  outage. A paired-region redeploy runbook is possible future work.
- **Automated, scheduled backups of anything.** Everything above is either a native Azure retention
  feature (Key Vault soft delete, blob versioning) or a manual procedure you run yourself. Nothing
  in this deployment runs a backup job on a timer.
- **A rehearsed, timed DR drill.** The RTO figures above are estimates based on reading the code
  and the runbook steps, not a measured recovery against a real deployment.
