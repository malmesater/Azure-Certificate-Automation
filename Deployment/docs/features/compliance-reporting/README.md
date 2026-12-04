# Feature: Compliance and reporting

The bot knows the expiry of every certificate and secret it manages, and the outcome of every
renewal/distribution/rotation it runs — but until this feature, that only lived in Application
Insights trace text (see [Notifications](../notifications/README.md) and the troubleshooting saved
queries in `Deployment/infrastructure/bot/modules/workspace_saved_queries.bicep`), which is fine for debugging one
incident but not for answering "how often do we land renewals inside the window?" or "which
targets keep failing?" over time.

This feature adds a structured, queryable, exportable trail for exactly those questions:

- A custom Log Analytics table (`AutoCertCompliance_CL`) that every renewal evaluation,
  distribution attempt, and Entra credential rotation evaluation appends a row to.
- An Azure Workbook ("AutoCert - Compliance and reporting") with three panels reading from
  that table: certificate/secret inventory, renewal SLA compliance, and lagging distribution
  targets.

Nothing here replaces the alert rules in `modules/alerts.bicep` (which still fire in near-real-time
off trace text) — this is the trend/reporting layer on top, not a faster alerting path.

## Data flow

```
CertificateActivities.EvaluateCertificateRenewal ──┐
DistributionActivities.DistributeToTarget/          ├──▶ ComplianceReportingService ──▶ Data Collection
  CheckDistributionStatus                           │      (Azure.Monitor.Ingestion)      Rule (DCR)
EntraCredentialActivities.PersistRotationOutcome ────┘                                        │
                                                                                                ▼
                                                                          AutoCertCompliance_CL
                                                                          (Log Analytics workspace)
                                                                                                │
                                                                                                ▼
                                                              "AutoCert - Compliance and reporting"
                                                                            Workbook
```

- **`ComplianceEvent`** (`src/AutoCert.App/Models/ComplianceEvent.cs`) is the row shape.
  One flexible schema covers three `EventType` values — `CertificateEvaluated`,
  `DistributionAttempt`, `SecretRotationEvaluated` — rather than one table per type; most columns
  are nullable because a given event type only populates a subset (e.g. `DurationMs` only applies
  to `DistributionAttempt` rows).
- **`ComplianceReportingService`** (`src/AutoCert.App/Services/ComplianceReportingService.cs`)
  posts rows via the [Logs Ingestion API](https://learn.microsoft.com/azure/azure-monitor/logs/logs-ingestion-api-overview)
  (`Azure.Monitor.Ingestion`), authenticating with the Function App's own managed identity. It is
  **purely best-effort**: every exception is caught and logged as a warning, never rethrown — a
  publish failure must never affect the certificate renewal, distribution, or credential rotation
  flow that's actually calling it. When `AutoCert__ComplianceReporting__*` app settings are
  absent (an older deployment that hasn't redeployed since this feature shipped), it silently
  no-ops instead of logging noise on every evaluation.
- Publishing happens inline in three existing Activity functions rather than a new timer-triggered
  sweep — `EvaluateCertificateRenewal` and `PersistRotationOutcome` already run roughly once per
  day per certificate/credential (the per-target eternal orchestrations' own natural cadence — see
  [Certificate Lifecycle](../certificate-lifecycle/README.md)), so no new schedule was needed to get
  daily inventory coverage.

## `WithinSlaWindow`

The SLA question this answers is narrow and deliberate: **was the renewal/rotation triggered while
the previous certificate/credential was still valid, rather than after it had already expired?**

- For a `CertificateEvaluated` row, it's only set when that evaluation actually triggered a renewal
  (`Outcome: "Renewing"`): `ExpiresOnUtc > TimeGenerated` — i.e. the renewal started before the
  certificate being replaced expired.
- For a `SecretRotationEvaluated` row, it's only set when a credential was actually added/replaced
  and there was a previous one to compare against: the previous credential's `CurrentExpiresAtUtc`
  compared against the completion time of this rotation.
- It is `null` for every other row (an evaluation that didn't trigger anything, a failure, a
  `DistributionAttempt` row) — there is nothing to compare against.

This is **not** the same thing as the ACME CA's own suggested renewal window (see
`CertificateRenewalScheduleEvaluator` / ACME Renewal Information) — it's a simpler, always-computable
signal of whether the bot is keeping up, independent of which CA is in use or whether it publishes
renewal hints at all.

## The Workbook

Deployed as `Microsoft.Insights/workbooks` by `Deployment/infrastructure/bot/modules/compliance_reporting.bicep`
(`displayName`: "AutoCert - Compliance and reporting"), scoped to the same Log Analytics
workspace as everything else. Open it from the workspace's Workbooks blade, or from Application
Insights (workspace-based, so both resolve the same underlying data) — see
[Enterprise Deployment Mode](../../setup/enterprise/README.md) if you're not sure which workspace
that is. Three panels, each filterable by a shared time-range picker:

1. **Certificate / secret inventory** — the latest known status per resource (`arg_max` by
   `ResourceName`), with days-until-expiry, sorted soonest-first.
2. **Renewal SLA compliance** — a daily line chart of what percentage of triggered renewals landed
   `WithinSlaWindow`.
3. **Lagging distribution targets** — targets with at least one failed distribution attempt in the
   selected window, ranked by failure rate, with average attempt duration.

## Querying directly

The table is a normal Log Analytics custom table, so it's queryable from the workspace's Logs blade
like anything else, and exportable via the same mechanisms (Logic Apps, Azure Monitor's
continuous export, `az monitor log-analytics query`) as platform logs:

```kusto
AutoCertCompliance_CL
| where TimeGenerated > ago(30d)
| where EventType == "DistributionAttempt" and Outcome == "Failed"
| summarize Failures = count() by TargetId, TargetType, ResourceName
| order by Failures desc
```

## Retention and cost

The table's retention is left unset in Bicep, so it inherits the Log Analytics workspace's own
default (e.g. the 31-day free allowance on the `PerGB2018` SKU `Deployment/infrastructure/bot/monitoring.bicep`
provisions) rather than being pinned to something longer — a longer `retentionInDays`/
`totalRetentionInDays` on this one table bills separately from the rest of the workspace. If you
want longer SLA-trend history, raise it after the fact once you've seen actual ingestion volume:

```powershell
az monitor log-analytics workspace table update `
  --resource-group <rg> --workspace-name <workspace> `
  --name AutoCertCompliance_CL --retention-time <days>
```

Ingestion volume is inherently low — one row per certificate/credential evaluation (roughly daily
per managed resource) plus one row per distribution attempt — so the Data Collection Endpoint/Rule
and custom table carry no meaningful fixed cost of their own; you pay only for what's actually
ingested, same as any other custom Log Analytics table.

## Known limitations

- **Not yet live-validated** — deployed and unit-tested (`ComplianceReportingServiceTests`), but
  never exercised against a real Data Collection Rule/table, so the Workbook's queries and the
  DCR's stream/column mapping have not been confirmed to actually match end-to-end in the portal.
- The Workbook is provisioned once at deploy time; a manual edit made in the portal will be
  overwritten on the next redeploy (same trade-off every other Bicep-managed resource here has).
- Inventory coverage is only as fresh as each resource's own natural evaluation cadence — a
  certificate/credential this bot has never evaluated (e.g. `Enabled: false`, or not managed by
  this endpoint) will not appear in the inventory panel, since nothing publishes a row for it.
