# Feature: Web UI

A small Vue 3 + TypeScript single-page app, served directly from the
Function App's own root URL — no separate hosting, no separate deployment
step beyond building it into `wwwroot/`.

```
https://<function-app-name>.azurewebsites.net/
```

## Pages

Manual view-switching (no Vue Router) via a `View` type union and
`v-if`/`v-else-if` in `App.vue` — five top-level pages:

| Page | Component | Shown when | Purpose |
| --- | --- | --- | --- |
| Setup | `SetupView.vue` | No DNS provider configured yet, or opened from another page's "Settings" button | Categorized settings (ACME Client / DNS Providers / Notifications) — configure the ACME account, add/edit/remove one or more DNS providers, and notification channels |
| Certificates | `CertificatesView.vue` | A DNS provider is configured (default landing page) | List/add/renew/revoke certificates |
| Automation | `AutomationView.vue` | Navigated to from Certificates | Create/edit/delete/enable-disable distribution targets, see last-run status |
| Entra ID Applications | `AppRegistrationsView.vue` | Navigated to from Certificates/Automation | List Entra ID application (App Registration) objects, manage credential rotation registrations |
| App Proxies | `AppProxyApplicationsView.vue` | Navigated to from any other page | Same as above, filtered to App Registrations/Enterprise Applications published via Microsoft Entra application proxy |

All five pages cross-link to each other via emitted events handled in
`App.vue` (`openSettings`, `openCertificates`, `openAutomation`,
`openAppRegistrations`, `openAppProxies`).

Deep-dive on what each of Certificates/Automation/Entra ID Applications
actually calls and does:
[../certificate-lifecycle/README.md](../certificate-lifecycle/README.md),
[../distribution/README.md](../distribution/README.md),
[../entra-credential-rotation/README.md](../entra-credential-rotation/README.md).

## Access control

The page shell itself is served through the app's catch-all HTTP route
(`src/AutoCert.App/Functions/Http/StaticPage.cs`) whenever **App
Service Authentication (Easy Auth)** is configured at all — deliberately
*not* gated on the caller being signed in yet, since it's the shell's own
JS (`api/client.ts`) that notices a 401 from an API call and redirects an
unauthenticated browser to sign in. Every actual API call still requires
a signed-in caller, and — if `AutoCert__RequireAppRoles` is enabled
— each mutating action additionally requires one of these app roles (any
role granting more than one still only needs one, since they compose —
see [Web GUI RBAC](../../getting-started/azure-setup.md#web-gui-rbac)):

| Action | App role(s) that grant it |
| --- | --- |
| View anything (certificates, distribution targets, Entra directory, settings) | `Reader`, or whichever role manages that resource, or `Admin` |
| Issue/renew a certificate | `CertificateContributor`, `DistributionContributor`, or `Admin` |
| Revoke a certificate | `CertificateContributor` or `Admin` |
| Manage distribution targets (Automation page) | `DistributionContributor` or `Admin` |
| Manage Entra credential rotation registrations | `EntraIDContributor` or `Admin` |
| Save settings (Setup page) | `Admin` only |

App roles are configured manually on the app registration's manifest — they
are **not** defined in Bicep. See
[../../setup/README.md](../../setup/README.md) for every other grant the bot's own
managed identity needs (unrelated to these user-facing app roles).

## Tech stack

Composition API, `<script setup lang="ts">`, `@tanstack/vue-table` for
sortable/filterable tables, `lucide-vue-next` for icons. `src/api/client.ts`
is the single HTTP client — `request<T>()` for plain calls,
`requestAsyncOperation()` + `waitForOperation()` for the 202+`Location`
long-running-operation pattern used by redistribute/rotate.

Building requires **Node.js** in addition to the .NET SDK, but only when
cutting a release or building from source locally — see
[../deployment-releases/README.md](../deployment-releases/README.md).

```powershell
cd src/AutoCert.App/ClientApp
npm install
npm run build   # vue-tsc --noEmit && vite build; outputs into ../wwwroot
```

## Code map

| Concern | Location |
| --- | --- |
| App shell / view switching | `src/AutoCert.App/ClientApp/src/App.vue` |
| Nav + page frame | `src/AutoCert.App/ClientApp/src/components/AppShell.vue`, `AppNav.vue` |
| Pages | `src/AutoCert.App/ClientApp/src/views/` |
| Shared components | `src/AutoCert.App/ClientApp/src/components/` |
| Status summary bar / filtering | `src/AutoCert.App/ClientApp/src/components/StatusSummaryBar.vue`, `SummaryTile.vue`, `ManagedSplit.vue`, `src/composables/useEntitySummary.ts` |
| Shared status badge + renewal cell | `src/AutoCert.App/ClientApp/src/components/StatusPill.vue`, `RenewalStatusCell.vue`, `StatusBadge.vue` |
| Shared automation target fields (Add certificate + Automation page) | `src/AutoCert.App/ClientApp/src/components/AutomationTargetFields.vue`, `src/utils/targetTypes.ts`'s `AutomationFieldsState` |
| Settings categories + DNS provider manager | `src/AutoCert.App/ClientApp/src/components/SettingsCategoryNav.vue`, `DnsProviderDialog.vue`, `src/views/SetupView.vue` (plus its per-area panels under `src/views/setup/`) |
| Design tokens | `src/AutoCert.App/ClientApp/src/styles/tokens.css` |
| Stylesheets | `src/AutoCert.App/ClientApp/src/styles/` — one file per UI area (`base`, `forms`, `tables`, `table-toolbar`, `data-table`, `badges`, `modals`, `navigation`, `settings`, `summary`, `drawer`, `detail-view`), imported in cascade order by `app.css` |
| Shared settings-panel plumbing | `src/composables/useSettingsSave.ts`, `src/components/SettingsCardList.vue` |
| Shared automation validation + parameter building | `src/utils/automationTarget.ts` — used by both `AddCertificateDialog.vue` and `AddDistributionTargetDialog.vue` |
| Automation page "By resource" grouping | `src/utils/automation.ts`'s `groupAutomationsByResource`/`getGroupStatus`, `src/components/AutomationResourceDrawer.vue` |
| Field help ("?" popover) | `src/AutoCert.App/ClientApp/src/components/HelpTip.vue` |

## Automation page: By resource / By automation

The Automation page has two views, switched in the table toolbar and remembered per browser:

- **By resource** (default): one row per resource, for every target type: an App Service site,
  gateway, API Management service, Front Door profile, Container App, AKS cluster, or VM/Arc
  machine. A resource is the same kind of resource, subscription, resource group and name. A
  machine's legacy per-web-server types (`azure.vm.windows.iis`, `arc.linux.nginx`, …) and
  its current ones count as the same machine. The row lists every certificate pushed to it, with
  the most urgent status among them
  (e.g. "1 of 3 failed"). This works like the Entra pages' one row per application. Clicking a
  resource with several certificates opens a drawer listing each one, with what it's used for on
  that resource (which IIS site and hostname, which services, which API Management hostname,
  which SSL certificate slot or Kubernetes secret) and its own Details,
  Redistribute, Edit and Delete, plus **Add certificate**, which opens the add dialog with the
  resource and its shared settings prefilled. A resource with one certificate opens that
  automation directly.
- **By automation**: the original list, one row per certificate × resource.

Only the display is grouped. Every certificate on a resource is still its own automation with
its own status, owners, scope and enabled flag, so certificates can still be added and managed
one at a time.
| API client + types | `src/AutoCert.App/ClientApp/src/api/client.ts`; `api/types.ts` re-exports one module per domain from `api/types/` (`certificates`, `distribution`, `entra`, `notifications`, `settings`) |
| Build output (git-ignored, generated) | `src/AutoCert.App/wwwroot/` |
| Catch-all serving route | `src/AutoCert.App/Functions/Http/StaticPage.cs` |
| Settings HTTP API | `src/AutoCert.App/Functions/Http/GetSettings.cs`, `UpdateSettings.cs` |

## Status summary bar

Certificates, Automation, Entra ID Applications, and App Proxies each render a `StatusSummaryBar`
above their page content (the Setup/Settings page does not, since it has no list of entities).
The bar shows four clickable tiles — **Valid / Warning / Failed / Informational** — plus a
"managed vs. not managed" split pill. Clicking a tile filters that page's table to matching rows;
clicking the already-active tile (or an implicit "All" reset) restores the full list. The tile
counts always reflect the full, unfiltered list — they don't change as you type in the search box
or apply a tier filter. The tier filter composes with (applies before) the existing text search.

"Managed" is derived, not stored: on Certificates it's `isIssuedByAutoCert &&
isSameEndpoint`; on Entra ID Applications/App Proxies it's `isOwnedByBot`; on Automation it's
`enabled`.

The Certificates page additionally has a **Status** column, joined client-side from
`GET /api/renewals` (no backend change) against each certificate by name. It shows the renewal
lifecycle state — `Scheduled · Renewing · Retrying · Checking · Not scheduled · Needs attention ·
Stopped · Not managed · Disabled` — with a client-only `Unknown` fallback for rows without a
matching renewal record. This is a separate concept from the existing certificate health badge
(expiry-derived), rendered next to it via `RenewalStatusCell`.

## Automation "Waiting → Running → outcome" lifecycle

`DistributionOutcome` (`AutoCert.Distribution/DistributionResult.cs`) has a `Running`
member, written by `DistributionActivities.DistributeToTarget` the instant a push attempt starts
(before calling the distributor), clearing any stale `LastError` at the same moment. Both the
automatic renewal-triggered path and a manual "Redistribute" funnel through this one activity, so
a target's row durably reflects reality — `Waiting` (never run) → `Running` (in flight) → a
terminal outcome (`Succeeded`/`Skipped`/`Failed`) — for any viewer, not just the one who triggered
it. `AutomationView.vue`'s table row additionally overrides the pill to `Running` immediately on
click (before the round-trip lands), matching what `AutomationDetailsDrawer` already showed.

A manual "Renew" (certificates) or "Rotate now" (Entra credentials) bypasses the orchestration
that normally owns that row's status, so nothing clears a stale failed/error state there on its
own the instant a fresh attempt starts — `CertificatesView.vue`/`EntraObjectDetailsDrawer.vue`
apply a client-only optimistic "Running" override for the duration of the request instead
(`RenewalStatusCell`'s `overrideRunning` prop).

## DNS provider manager

The backend already runs every DNS provider type that has credentials configured concurrently
(`Program.cs`'s `IEnumerable<IDnsProvider>` registration) — each certificate picks its provider by
name. The Settings page's **DNS Providers** category (`DnsProviderDialog.vue`) lets you add, edit,
and remove providers one at a time via `PUT /api/settings` with either `dnsProviderType` +
`dnsProviderFields` (upsert) or `dnsProviderRemove` (a catalog key to clear) — each request only
ever touches that one provider's own `AutoCert__<Key>__*` app settings, leaving every other
configured provider untouched. `GET /api/settings` reports every configured provider as
`configuredDnsProviders: ConfiguredDnsProvider[]`.

**Scope note:** this supports several *different* provider types side by side (e.g. Azure DNS for
one zone and Cloudflare for another). It does not support multiple separate *accounts* of the
*same* provider type (e.g. two independent Cloudflare accounts) — each provider type still has
exactly one credential slot in `AutoCertOptions`/app settings; that would need a new
credential-storage model.

Azure DNS/Azure Private DNS's optional "Zones" pin field (`DnsZoneListField.vue`) is a repeatable
subscription/resource-group/domain-name row editor rather than a raw text field — each row can
optionally pin its own subscription, so zones split across several subscriptions/resource groups
can be configured together. See `AzureDnsZoneReference.Parse` for the underlying
`resourceGroup/zoneName` / `subscriptionId/resourceGroup/zoneName` string format the rows
serialize to/from.

## Multi-target notifications

The Notifications category supports several webhook targets and several e-mail recipient groups,
each with its own event subset (e.g. failures to one Teams channel, everything else to another) —
see [../notifications/README.md](../notifications/README.md) for the full backend model
(`WebhookTarget`, `EmailRecipientGroup`) and CRUD API shape. E-mail recipients are entered through
a reusable chip/tag input (`EmailChipListInput.vue`) instead of a raw comma-separated field.
