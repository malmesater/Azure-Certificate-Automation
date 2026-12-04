# Feature: Deployment & releases

Build once, deploy many times: every environment is deployed or updated from an already-built,
versioned package, so the deploying machine needs neither the .NET SDK nor Node.js.

## Where packages come from

`Deployment/settings/release.settings.json`'s `source` decides:

| `source` | Packages come from | Use it when |
| --- | --- | --- |
| `github` | The GitHub Releases of `gitHubRepository` (`owner/name`), e.g. `malmesater/Azure-Certificate-Automation`. The download URL is public, so there is nothing to sign and no storage account. | You run published releases — the default in the public repository |
| `storage` | A release storage account of your own (`resourceGroup` / `storageAccountName`), which `Development/Release.ps1` builds and publishes to | You build your own packages, deploy `-BuildFromSource`, or use the preview channel |

`-Version` picks a release either way: `latest` (the default), or a version such as `1.2.1`,
which with `github` is looked up as the tag `v1.2.1`. GitHub Releases carry stable releases only,
so `-Channel preview` needs `storage`. `-BuildFromSource` always uploads to a storage account,
whatever the source.

The running app checks the same source for newer releases: the GitHub Releases API for `github`,
the release blob's metadata for `storage`.

## Scripts

| Script | Purpose | Requires |
| --- | --- | --- |
| `Development/Release.ps1` | Build the web UI + app once, zip it, upload to private Blob Storage as both a version-pinned blob and a `latest` alias | .NET SDK, Node.js |
| `Development/Upload.ps1` | Upload-only half of `Release.ps1`'s last two steps — re-pushes an already-built local zip from `Deployment/releases` without rebuilding. The way to promote an already-validated preview build to stable byte-for-byte: `Upload.ps1 -Version <x> -Channel stable` after `Release.ps1 -Version <x>` (preview) has been checked out | Azure CLI only |
| `Deployment/Deploy.ps1` | One-command full deploy — provisions infrastructure (`main.bicep`) and pulls a pre-built release via Bicep's `onedeploy` extension in the same ARM deployment | Azure CLI only (unless `-BuildFromSource`) |
| `Deployment/Update.ps1` | App-settings-safe redeploy of a release onto an already-deployed Function App — never touches `siteConfig`, so saved DNS/ACME config on the Settings page is untouched | Azure CLI only |
| `Deployment/Upgrade.ps1` | Snapshots a live deployment's app settings (ACME endpoint/contacts, DNS provider config, including secrets) into `main.parameters.json`'s `botAdditionalAppSettings` before an infrastructure upgrade, so `Deploy.ps1` doesn't silently wipe them | Azure CLI only |
| `Deployment/tools/Build-ArmTemplates.ps1` | Recompiles the committed ARM JSON (`main.json`, `azuredeploy.json`, …) from the settings *templates*, so your own settings never end up in a commit; `-Check` verifies they are up to date (run by CI) | Azure CLI with Bicep |

**Safety checks before anything is deployed.** `Deploy.ps1` and `Update.ps1` both check that
the requested release exists, and with `storage` that Azure can download from the release storage account (public network access on, firewall not
limited to IP rules, which only admit your own machine — "onedeploy" downloads from Azure's side)
`Deploy.ps1` also refuses to redeploy over an existing
Function App when that would delete or roll back settings made on its Settings page — run
`Upgrade.ps1` first. `Deploy.ps1 -WhatIf` runs every check and previews the ARM changes without
deploying.

**Release storage access.** Download links (SAS) are signed with your own Entra ID identity when it
has a Storage Blob Data role on the release storage account — Reader to deploy, Contributor to
upload a `-BuildFromSource` build — and fall back to the account key otherwise. With the role in
place, `Deploy.ps1` and `Update.ps1` need no account key at all; `Development/Release.ps1` and
`Upload.ps1` still publish with it, so the account keeps shared-key access enabled for now.

With `storage`, run `Release.ps1` at least once before the first `Deploy.ps1` (even with
`-BuildFromSource`) — `main.bicep` also grants the bot read access to the
release storage account, which only exists once `Release.ps1` has created
it. With `github` there is no storage account and no such grant.

## Release channels (`storage` only)

Two parallel channels live in the same release storage account, each holding
the same blob-naming scheme (`autocert-vX.Y.Z.zip` /
`autocert-latest.zip`) in its own container —
`releases` for **stable** and a second `preview` container
(`Deployment/settings/release.settings.json`'s `containerName` /
`previewContainerName`). All four scripts take a `-Channel stable|preview`
parameter:

Publishing and deploying default in opposite directions, deliberately — publishing a build is
routine sprint work and should default somewhere safe to iterate (preview); starting or updating
an actual environment should default to the safe, already-validated channel (stable) unless you
explicitly ask for preview:

- **`Release.ps1 -Channel <channel>`** builds from source and publishes to
  that channel's container. Defaults to `release.defaultChannel` (`preview`).
- **`Upload.ps1 -Channel <channel>`** re-uploads an already-built local zip
  (from a prior `Release.ps1` run) without rebuilding. This is the real
  "promote to stable" action: `Release.ps1 -Version 1.0.0` (preview, the
  default) builds and publishes for testing; once that build has been
  validated, `Upload.ps1 -Version 1.0.0 -Channel stable` ships the exact
  same already-tested zip to stable — byte-for-byte, no second build that
  could drift from what was actually validated. Also defaults to
  `release.defaultChannel` (`preview`) — publishing to `stable` is always
  this kind of deliberate, explicit action, normally taken once per sprint.
- **`Deploy.ps1 -Channel <channel>`** provisions a Function App that tracks
  that channel: it pulls the package from the matching container, and the
  deployment records its own channel as the
  `AutoCert__Release__Channel` app setting. Defaults to **`stable`**
  (not `release.defaultChannel`) — a deployment always starts on the safe,
  already-validated channel; preview is only ever an explicit
  `-Channel preview` opt-in, e.g. to try out unreleased sprint work in a test
  environment.
- **`Update.ps1 -Channel <channel>`** is different again: since it's
  app-settings-safe by design (it never touches `AutoCert__Release__Channel`
  or any other app setting), it does not simply default to `stable` either.
  When `-Channel` is omitted it first reads the target Function App's own
  recorded channel and matches it — so a routine update never silently moves
  a stable deployment onto preview bits, or vice versa. It only falls back
  to `stable` (matching `Deploy.ps1`'s own default) when the target has no
  recorded channel yet (a deployment from before channels existed).

A deployment's `AutoCert__Release__ContainerName` app setting always
already points at the container matching its own channel, so
`Services/UpdateCheckService.cs` needs no channel-branching logic — a stable
deployment's daily check only ever compares against the stable channel's
`latest` blob, and a preview deployment's only against the preview channel's.
Its log/notification text does say which channel triggered it
(`ReleaseOptions.Channel`, absent ⇒ `stable`, matching every pre-Phase-35
deployment's real behaviour).

## Feature flags

`AutoCertOptions.FeatureFlags` (a `Dictionary<string, bool>`, checked
via the `IsFeatureEnabled(name)` extension) lets a preview build ship a
half-finished capability switched off by default — every flag defaults to
`false` when unset. Set one per-environment with no Bicep changes needed,
using the existing generic `botAdditionalAppSettings` passthrough
(`Deployment/infrastructure/main.bicep`'s `botAdditionalAppSettings` parameter):

```json
{ "name": "AutoCert__FeatureFlags__SomeCapability", "value": "true" }
```

## Deployment topology

Everything the bot needs — Function App, storage (blobs + distribution/
Entra registry tables), Key Vault, App Insights, Log Analytics, optional
Event Grid bridge — lives in a single resource group
(`Deployment/infrastructure/bot/azuredeploy.bicep`). `Deployment/infrastructure/main.bicep` is an optional
subscription-scoped orchestrator that creates the resource group for
greenfield subscriptions; `bot/azuredeploy.bicep` is deployable standalone
for finer control.

```
Subscription
├── contoso-rg-bot-p                      [Deployment/infrastructure/bot/azuredeploy.bicep]
│   Function App | App Service Plan | Storage (blobs + registry Tables)
│   Key Vault | App Insights | Log Analytics | optional Event Grid bridge
│
└── (many) target resource groups — App Services, Front Door profiles, Arc machines
```

## Naming

All resource/resource-group names are derived from
**`Deployment/settings/naming.settings.json`** (customer prefix, workload token, region
code, instance, environment letter) — never edited directly in the `.bicep`
templates or parameter files. See `Deployment/docs/reference/naming.md` for the full
reference.

## Existing-resource references

**`Deployment/settings/default.settings.json`** is the opt-in registry of resources
that already exist and that the bot should be granted access to — DNS
zones, App Service sites, Front Door profiles, Arc machines, an existing
Key Vault, the release storage account, and which subscription to target.
Nothing in this file is auto-discovered; every entry is an explicit,
reviewable grant. See [../../setup/README.md](../../setup/README.md) for exactly what
each entry grants and how to grant/revoke it manually if needed.

## Versioning

`MAJOR.MINOR.PATCH` ([Semantic Versioning](https://semver.org/)). When bumping, update
`Directory.Build.props`'s `<Version>`, `ClientApp/package.json`'s
`version`, and add a dated entry to [`CHANGELOG.md`](../../../../CHANGELOG.md) together.

## Update notifications

The bot checks its release source daily (06:00 UTC,
`Functions/Timer/CheckForUpdates.cs`) — the latest GitHub Release, or the release storage
account's `autocert-latest.zip` metadata — and sends an `UpdateAvailable` event through every
notification channel (see [../notifications/README.md](../notifications/README.md)) when a newer
version is published — once per version: the last version announced is remembered in the bot's own
storage (`autocert-state/update-check/`), so a deployment that stays behind is not reminded every
day.

The web UI shows it too: the footer says **Version X is available**, linking to the release notes
when the source is GitHub Releases (`GET /api/version`, checked at most once an hour).

## Code map

| Concern | Location |
| --- | --- |
| Deployment scripts | `Deployment/Deploy.ps1`, `Release.ps1`, `Upload.ps1`, `Update.ps1`, `Upgrade.ps1` |
| Bot RG stack | `Deployment/infrastructure/bot/azuredeploy.bicep` |
| Subscription orchestrator | `Deployment/infrastructure/main.bicep` |
| Naming convention | `Deployment/settings/naming.settings.json`, `Deployment/docs/reference/naming.md` |
| Existing-resource references | `Deployment/settings/default.settings.json` |
| Update-only redeploy | `Deployment/infrastructure/update/azuredeploy.bicep` |
| Daily update check | `src/AutoCert.App/Functions/Timer/CheckForUpdates.cs` |
| Release channels | `Deployment/settings/release.settings.json`, `Services/UpdateCheckService.cs`, `Options/ReleaseOptions.cs` |
| Feature flags | `Options/AutoCertOptions.cs` (`FeatureFlags`, `IsFeatureEnabled`) |
