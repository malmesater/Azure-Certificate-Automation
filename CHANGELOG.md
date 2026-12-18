# Changelog

All notable changes to Azure Certificate Automation (AutoCert) are documented here, newest first.
Format loosely follows [Keep a Changelog](https://keepachangelog.com/); versioning follows
[Semantic Versioning](https://semver.org/): a MINOR version adds capabilities without breaking a
running deployment, a PATCH version fixes something that already shipped.

- Current version: **1.4.4**.

---

## [1.4.4] - 2026-12-18

### Added

- **A private endpoint subnet the Enterprise deployment creates now gets an NSG and a route
  table.** Both are placed in the virtual network's subscription and resource group, not with
  AutoCert's resources, and private endpoint network policies are enabled so they apply to the
  endpoints' traffic. Names follow AutoCert's naming standard (`<prefix>-nsg-autocert-pe-<region>-<instance>-<env>`
  and `-rt-`) unless you give your own: in the "Deploy to Azure (Enterprise)" form under
  **Create a new subnet**, or with `network.privateEndpointSubnetNsgName` /
  `privateEndpointSubnetRouteTableName` for `Deploy.ps1 -Enterprise`. A name that already exists
  there is attached as it is and never modified; otherwise the NSG is created with Azure's default
  rules and the route table empty. A subnet that already exists is still never changed.

### Fixed

- **Enterprise deployment: alert rules failed.** The three log alerts (renewal failure,
  distribution failure, certificate near expiry) queried the Log Analytics workspace with the
  classic Application Insights table names, which only resolve on the Application Insights
  resource: "Failed to resolve table expression named 'traces'". They now scope to the Application
  Insights resource.
- **Enterprise deployment: the HTTP 5xx alert failed** with "Couldn't find a metric named Http5xx":
  Flex Consumption apps don't publish that metric. It is now a log alert on Application Insights'
  request telemetry (`alert-autocert-http-5xx-log`, HTTP status 500 and up).
- **Enterprise deployment: the App Service plan's diagnostic setting failed** with "CategoryGroup:
  'allLogs' is not supported": a plan has no log categories. It now sends metrics only.

---

## [1.4.3] - 2026-12-18

### Fixed

- **Enterprise deployment failed with purge protection turned off.** Choosing "off" for Key Vault
  purge protection (in the "Deploy to Azure (Enterprise)" form, or
  `dataProtection.enablePurgeProtection: false` with `Deploy.ps1 -Enterprise`) made the Key Vault
  deployment fail with "The property "enablePurgeProtection" cannot be set to false", because Key
  Vault's API never accepts false for that property, even on a new vault. The template now leaves
  the property out instead, so the vault is created without purge protection. A vault that already
  has purge protection keeps it; that cannot be undone.
- **"Deploy to Azure (Enterprise)" form: wrong subnet lists and private DNS status.** Azure
  Resource Graph returns true/false as 1/0, and the form's filters treated 0 as true. So the
  integration subnet list showed every subnet, not only those delegated to
  `Microsoft.App/environments`; the private endpoint subnet list was always empty; and the check of
  which private DNS zones exist passed 1/0 to the template instead of true/false. The form now
  compares the values explicitly. If you deployed with 1.4.1 or 1.4.2, check that the integration
  subnet you picked is delegated to `Microsoft.App/environments`.

---

## [1.4.2] - 2026-12-18

### Added

- **"Deploy to Azure (Enterprise)" can create the private endpoint subnet.** On the Network step,
  "Private endpoint subnet" now offers **Create a new subnet** besides using an existing one: give a
  name and a free address range (/16 to /28; /27 recommended). The form shows the virtual network's
  address space and the ranges already in use, and refuses a name that already exists. The subnet
  is created in the virtual network's resource group with private endpoint network policies
  disabled and no NSG or route table, before the private endpoints and the Function App's VNet
  integration. Creating it needs Network Contributor on the virtual network, and an Azure Policy
  that requires an NSG on every subnet blocks it; then ask the platform team to create the subnet.
- **`Deploy.ps1 -Enterprise`: `network.privateEndpointSubnetAddressPrefix`.** Optional, in
  `enterprise.settings.json`. When set and the private endpoint subnet doesn't exist, the
  deployment creates it with that range. When the subnet already exists the setting is ignored, so
  an existing subnet (and its NSG or route table) is never rewritten; it is also ignored with
  `-SkipEnterprisePreflight`.

### Fixed

- **"Deploy to Azure (Enterprise)" failed on the Security step** with "Failed to create element of
  type: 'Microsoft.Solutions.GraphApiControl'". The form no longer looks up the app registration
  behind the client ID; it still checks that the value is a GUID. Copy the Application (client) ID
  that `Pre-install.ps1` printed, not the object ID.

---

## [1.4.1] - 2026-12-18

### Added

- **Telia CA-Service presets in Settings → ACME Client.** "Directory endpoint" offers Telia
  CA-Service production (`https://acme.trust.telia.com/directory`) and its staging environment
  (`https://pp-acme.trust.telia.com/directory`), so neither has to be entered as a custom endpoint.
  A deployment that already points at one of these URLs now shows it under its name instead of as
  "Custom endpoint…"; nothing else changes. Telia issues one ACME account per certificate product
  (RSA DV, RSA OV, EC DV): add one entry per product under ACME accounts, as before.
- **"Deploy to Azure" form: instance, automatic region code and your own environment.**
  - **Instance:** choose 01–10, to run several AutoCert instances side by side in one
    subscription and environment.
  - **Region code:** a list instead of a text box. "Automatic" (the default) takes the standard
    code for the region selected above (`sc` for Sweden Central, `we` for West Europe, … from
    `Deployment/infrastructure/regionCodes.json`); "Custom…" lets you type your own.
  - **Environment:** besides p, t and d, "Custom…" takes your own token of 1–4 lowercase letters
    and digits, e.g. `prod` or `qa`.
  - The same works with `Deploy.ps1`: `naming.regionCode` may be `auto` (the new template default),
    and `naming.environment` may be up to four characters.
- **"Deploy to Azure (Enterprise)" button.** Deploys Enterprise mode from the Azure portal, from
  the latest GitHub Release, with its own form
  (`Deployment/infrastructure/uiFormDefinition.enterprise.json`) on the same `portal.json`.
  - **Network:** lists the virtual networks in the chosen region across your subscriptions. The
    integration subnet list only offers subnets delegated to `Microsoft.App/environments`; the
    private endpoint list only offers subnets without a delegation.
  - **Private DNS:** checks which of the five `privatelink` zones exist in the chosen resource group
    and are linked to the virtual network, and creates and links the missing ones, as
    `Deploy.ps1 -Enterprise` does. Azure Policy registration is also offered.
  - **Monitoring, identity, data protection:** existing or new Log Analytics workspace, action
    group or alert e-mails, own or existing user-assigned identity, storage and Key Vault SKUs, and
    soft-delete retention. Purge protection must be confirmed, like `-AcceptPurgeProtection`.
  - **Sign-in:** asks for the client ID that `Pre-install.ps1` printed and warns when it can't find
    AutoCert's app roles on that app registration. Run `Pre-install.ps1` before the deployment.
  - The deployment and later updates fetch AutoCert from GitHub, so AutoCert must be able to reach
    GitHub. The firewall allowlist now lists the download hosts. Where that isn't allowed, deploy
    with `Deploy.ps1 -Enterprise` from your own release storage account instead.
  - The setup and the steps after the deployment are documented in
    `Deployment/docs/setup/enterprise/README.md` under "Deploy to Azure from GitHub". The standard
    button is unchanged.
- **"Update from GitHub" button.** Updates an installation made with a Deploy to Azure button
  (standard or Enterprise) from the portal. You choose the Function App, and optionally a version
  to install or roll back to.
  - Like `Update.ps1`, it only replaces the code (`Deployment/infrastructure/update/portal-update.bicep`),
    so settings made in the web UI are kept. Running an installation button again would reset
    them, and the docs now say so.
  - See "Updating from the Azure portal" in `Deployment/docs/getting-started/deployment-setup.md`.
- **"How to update" link in the web UI.** When a newer release is available, the footer now links
  to the update instructions next to "Version X is available".

### Fixed

- **A second instance shared the first instance's resource group and storage account.** Resource
  group and storage account names left the instance number out, so `naming.instance: "02"` (which
  the naming docs suggested for a side-by-side deployment) landed in instance 01's resource group
  and reused its storage account, target registry included. Instances other than 01 now carry the
  instance number in both names (`contoso-rg-aca-02-p`, `contosostaca02p…`). Instance 01 keeps its
  names, so existing deployments are unaffected. `Upgrade.ps1` reads the new resource group names
  correctly.

- **IONOS: creating the DNS-01 TXT record.** The record was posted as a single JSON object, but
  IONOS's `POST /v1/zones/{zoneId}/records` takes an array of records, so validation could not
  get past creating the record. The bot now sends an array, like the United Domains provider,
  which uses the same API.
- **PowerDNS: an endpoint without `/api/v1`.** The PowerDNS API lives under `/api/v1`, but the
  bot used the endpoint exactly as entered, so the URL the docs suggested
  (`https://powerdns.example.com:8081`) returned 404 on every call. A bare server URL now gets
  `/api/v1` added; a URL that already has a path is used as is.
- **DNS provider setup docs and field help, checked against each provider's current API.**
  - Route 53: the documented IAM policy allowed only `route53:ChangeResourceRecordSets`, while the
    bot also needs `route53:ListHostedZones` and `route53:ListResourceRecordSets`. With the old
    policy, listing zones failed with `AccessDenied`.
  - Cloudflare: the docs offered a Global API Key as an alternative. It never worked: the bot
    sends `Authorization: Bearer`, which Cloudflare accepts only for API tokens.
  - Gandi: the docs said to create an API key. Gandi deprecated those in March 2025, and the bot
    authenticates with `Bearer`, which needs a personal access token (PAT). The field is now
    labelled "Personal access token".
  - GoDaddy: a Production key (not OTE) is needed, and GoDaddy grants DNS API access only to
    eligible accounts; an ineligible account gets `403 ACCESS_DENIED` on every call.
  - TransIP: the docs described an API token. The bot signs with a private key kept in its Key
    Vault, so the steps now cover generating the key pair and importing the private key.
  - IONOS and United Domains: one API key in the form `prefix.secret`, not a separate key and
    secret. Akamai Edge DNS: the four EdgeGrid values to fill in. Regfish: "API key", as in the
    web UI.

---

## [1.4.0] - 2026-12-04

### Added

- **Notifications when an automation fails.** A certificate that renewed fine but could not be
  installed on one of its targets (an Arc machine, App Service, gateway, …) used to be reported
  nowhere but the logs and the Automation page; no webhook, e-mail or service desk ticket was sent,
  because the `Failed` event only covers issuing or renewing the certificate itself. The new
  `AutomationFailed` event is sent once per failed target, with the target's name and the error
  the distributor reported. Choose it per webhook target, e-mail recipient group and service
  desk, like the other events.
  - **One ticket per target.** A machine that keeps failing opens one service desk ticket however
    many renewals it misses; another machine failing for the same certificate gets its own.
  - **Tickets close themselves.** When that target succeeds again, or has nothing left to do, the
    ticket it opened is closed with a note, on providers that can close tickets.
  - Targets saved earlier keep the events they had: edit the target and tick the new event.
- **"Send test" on every notification target.** Each webhook target, service desk and e-mail
  recipient group in Settings has a button that sends one real message through the saved target and
  shows what the other end answered (`POST /api/notifications/test`). A service desk test creates a
  ticket and closes it again where the service desk allows it; a webhook test never shows the
  endpoint URL. It tests the configuration the app is running with, so restart after saving first.
- **Transient distribution failures are retried.** A target that fails with a 409 "still
  processing" (such as the Arc Key Vault extension still installing an earlier change), 429, 503 or
  504 is tried again after two minutes and again after five, before the failure is reported. Only
  the final outcome reaches the notification channels, so a conflict that clears by itself no longer
  opens a ticket.

### Fixed

- **A rejected settings change says why.** When Azure refused the write to the Function App's
  settings, the web UI showed a bare "Request failed (HTTP 500)" and the reason was only in the
  logs. The answer is now `502` with Azure's own message ("AppSetting with name … is not allowed"),
  plus a hint about the Website Contributor role on a `403`. The web UI also showed a generic
  message for every `400`: an endpoint that returned its reason as a bare string was never read.
  Both now come through.

### Changed

- **The log says why a target was skipped.** `Distribution skipped` now carries the distributor's
  reason ("All bound hostnames already reference the current certificate thumbprint", "The
  certificate-renewal script reported no new certificate to install", …), where it used to log only
  the target id.
- **The event list in Settings is grouped.** The certificate events come first, then the
  automation and Entra ID credential events, and "A newer AutoCert version is available" is last.
- **Event labels say what they cover.** "Certificate issued/renewed/distributed" and "Certificate
  issuance/renewal/distribution failed" are now "Certificate issued/renewed" and "Certificate
  issuance/renewal failed": `Completed` is sent when the certificate is in Key Vault, before it is
  distributed, and `Failed` never covered the distribution.

---

## [1.3.2] - 2026-12-04

### Fixed

- **Saving a service desk target in the web UI no longer fails with HTTP 500.** A new target got an
  id from `crypto.randomUUID()`, which contains hyphens, and the server put that id into the name of
  the target's credential app setting (`AutoCert__ServiceDesk__{id}__ApiToken`). Azure rejects
  hyphens in app setting names ("AppSetting with name … is not allowed"), so the write to the
  Function App's settings failed and surfaced as a 500. The web UI now creates ids without hyphens
  (the same format the server itself generates), and the server answers `400` with a reason, instead
  of `500`, for any id that could not be used in an app setting name (anything other than letters,
  digits and underscores).
  Existing service desk targets are unaffected: none could have been saved with a hyphenated id.

---

## [1.3.1] - 2026-12-04

### Fixed

- **The Deploy to Azure button opens its form.** The portal refused it with "The uiFormDefinition does
  not contain $.view.outputs.parameters corresponding to all the required template parameters":
  `main.json`'s defaults come from the settings files, which Bicep emits as variable references
  the portal cannot evaluate, so it treated them all as required. The button now deploys a new,
  thin `Deployment/infrastructure/portal.json` that takes only what the form asks for and passes
  it to `main.bicep`.

- **Updated contributing.**

---

## [1.3.0] - 2026-12-04

### Added

- **Deploy published releases straight from GitHub Releases.** `release.settings.json`'s new
  `source` setting: `github` deploys and updates from a public repository's GitHub Releases
  (`gitHubRepository`) — no storage account and nothing to build — while `storage` keeps using a
  release storage account of your own. The running app's daily update check follows the same
  source. Existing settings files without the key keep using `storage`.
- **`CONTRIBUTING.md` and `SECURITY.md`**: how to report bugs, contribute, and report a
  vulnerability privately.
- **Deploy to Azure button.** The README's button deploys the latest release from the Azure portal,
  with a form for the region and the naming prefix, region code and environment — no tools needed.
  `main.bicep` has a new optional `namingOverrides` parameter for it; `Deploy.ps1` does not use it.
- **The web UI says when an update is available.** The footer shows "Version X is available", linking
  to the release notes on GitHub (`GET /api/version`, checked at most once an hour).
- **`Deploy.ps1 -WhatIf`** runs every check and previews the ARM changes (`az deployment sub
  what-if`) without deploying anything.
- **CI** (`.github/workflows/ci.yml`): .NET tests, the ClientApp build, Bicep compilation with a
  check that the committed ARM JSON matches its Bicep source, and PSScriptAnalyzer. New
  `Deployment/tools/Build-ArmTemplates.ps1` recompiles that JSON from the settings templates, so
  nobody's own settings can end up in it.

### Changed

- **Every `Deploy.ps1` path deploys code through "onedeploy".** `-BuildFromSource` without
  `-Enterprise` used to push through Kudu (`config-zip`) after a separate infrastructure
  deployment; it now uploads to release storage and deploys in the same ARM deployment, like
  every other path.
- **Release storage access prefers your own identity.** `Deploy.ps1` and `Update.ps1` sign the
  package link (user delegation SAS) and upload `-BuildFromSource` builds with your Entra ID
  identity when it has a Storage Blob Data role, falling back to the account key.
- **The footer says "Created by malmesater"**, linking to the project's GitHub repository, instead of
  "Powered by Malmesater Cloud".
- **`Deploy.ps1 -Location` defaults to the parameters file's own `location`** instead of a
  hard-coded `swedencentral`.
- **Documentation reviewed throughout.** A rewritten README, quick start and deployment guide;
  about 130 broken links fixed (most dated from the move into `Deployment/` and `Development/`);
  corrected required permissions (the deployment creates role assignments, so Contributor alone is
  not enough), settings file examples that no longer matched the templates, and an app setting
  that never existed; examples use `contoso` names throughout.

### Fixed

- **"Update available" is announced once per version.** Webhook and e-mail notifications were sent
  every morning for as long as a deployment stayed behind; the last version announced is now
  remembered in the bot's own storage.
- **`Deploy.ps1` no longer silently wipes web UI settings.** Redeploying over an existing Function
  App is refused when it would delete or roll back settings made on its Settings page (ACME, DNS
  providers, service desk targets and their tokens) — run `Upgrade.ps1` first, or pass
  `-SkipAppSettingsCheck`.
- **A release storage firewall is caught before deploying.** "onedeploy" downloads the package
  from Azure, so a firewall that only admits your own IP failed the deployment with a 403 deep
  inside ARM. `Deploy.ps1` and `Update.ps1` now check first (`-SkipReleaseStorageCheck`
  overrides), and also check that the requested package exists.
- **Zammad tickets with only an API token.** The ticket was sent without a customer, which
  Zammad rejects. With no requester e-mail it is now filed on the token's own user (looked up via
  `/api/v1/users/me`); a requester e-mail is sent as `guess:<email>`, so Zammad creates that user
  instead of rejecting an unknown address.

---

## [1.2.1] - 2026-10-25

### Added

- **A whole Remote Desktop Services deployment, not just the gateway.** New Windows service
  **Remote Desktop Services (Connection Broker)** (`rdsdeployment`): register it on the deployment's
  Connection Broker and the bot sets the renewed certificate on every role the deployment has —
  Gateway, Web Access, Publishing and Redirector — like `Set-RDCertificate` per role, skipping roles
  already on the certificate. The machine fetches the certificate from Key Vault itself with its own
  managed identity, like Apache, because the Key Vault extension's key is non-exportable and
  `Set-RDCertificate` must pass it on to the other role servers. New script:
  `Development/agents/windows-rds/Update-Cert.ps1`. Not yet run against a live deployment. The
  existing Remote Desktop Gateway service stays for a stand-alone gateway.

### Fixed

- **Editing an automation now takes effect right away.** Ticking another service on an existing
  automation (for example Remote Desktop Gateway), or changing its resource, site, paths or other
  settings, used to apply only at the next renewal — saving an edit never started a push, unlike
  adding one. It now starts a push when the edit changes what is pushed where, when the
  certificate already exists and the same rules as for a new automation allow it. Changing only
  owners, tags or scope pushes nothing. As when adding, the push runs for every enabled automation
  on that certificate.
- **Redistribute is available on an automation that succeeded.** The button was hidden unless the
  last run failed, so a change made on the server side, or a service ticked afterwards, could not
  be pushed without deleting and re-adding the automation. It is still hidden while a push is
  running.

---

## [1.2.0] - 2026-10-24

### Added

- **Remote Desktop Gateway on Windows machines.** Windows VM and Arc targets can now tick
  **Remote Desktop Gateway** (`rdgateway` in `services`). After each renewal the bot selects the
  certificate the Key Vault extension delivered as the RD Gateway SSL certificate and restarts the
  `TSGateway` service, so the gateway rotates its certificate along with IIS and Apache2. New script:
  `Development/agents/windows-rdgateway/Update-Cert.ps1`. Not yet verified on a live RD Gateway
  server.

### Changed

- **Settings are templates now, and `Deployment/` is tidier.** The tracked templates live in
  `Deployment/settings/templates/` (`*.example.json`, same folder layout as `settings/`); the file
  the scripts and Bicep read is your own git-ignored copy directly under `Deployment/settings/`
  (`naming.settings.json`, `default.settings.json`, `main.parameters.json`, ...). `Deploy.ps1` creates the missing copies on the first run, lists
  them and stops so you can fill them in; `Update.ps1`, `Upgrade.ps1`, `Pre-install.ps1`,
  `Release.ps1` and `Upload.ps1` do the same. Your values are never committed and `git pull` never
  overwrites them.
  - **Layout:** `Deployment/` now holds only `Deploy.ps1`, `Update.ps1`, `Upgrade.ps1` and
    `Pre-install.ps1` (formerly `New-AppRegistration.ps1`) as files. All Bicep (`main.bicep`,
    `main.json`, `types.bicep`, `bot/`, `modules/`, `update/`) moved to `Deployment/infrastructure/`,
    and `main.parameters.json` moved to `Deployment/settings/` (an existing one is moved there
    automatically). `README-naming.md` is now the docs page `Deployment/docs/reference/naming.md`.
  - **Upgrading an existing clone:** the old tracked settings files are replaced by templates, so
    `git pull` stops if you edited them. Back up your edited `Deployment/settings/*.json` first, pull,
    then copy your values into the working copies the first run creates.
  - Verified by compiling: `main.bicep`, `bot/azuredeploy.bicep` and `update/azuredeploy.bicep` build
    with Bicep 0.48.1 from the new location and produce the same templates as before the move. The
    compiled `main.json`, `bot/azuredeploy.json`, `update/azuredeploy.json` and
    `bot/modules/appservice_rbac.json` were regenerated (new `templateHash`, updated descriptions;
    `appservice_rbac.json` was already out of date with its Bicep source and now matches it).
- **Windows machines get the Key Vault extension version that fits their OS.** The bot reads the
  machine's Windows build from Azure and installs `KeyVaultForWindows` **4.0** on Windows Server
  2022 and newer, and stays on the latest **3.x** for Server 2019 and older (4.0 doesn't install
  there). If the OS can't be determined (a deallocated VM, an agent that hasn't reported) it uses
  3.x, and a machine already on 4.x never goes back (Azure rejects downgrades). 4.0 uses a
  different settings schema, which the bot now writes and reads. Not yet verified on a live 4.0
  machine; 4.0 validates the certificate chain before installing and fails provisioning if it
  doesn't validate.
- **Key Vault extension automatic upgrade is on** (`enableAutomaticUpgrade`) for Windows and Linux,
  VMs and Arc machines. Azure keeps the extension on the latest minor/patch of its major version.

### Fixed

- **Key Vault extension on Arc Windows machines could not get a token.** `KeyVaultForWindows` 4.x
  asked the Azure IMDS address, which does not exist on an Arc machine, and failed provisioning with
  "Failed to download one or more certificates … AcquireToken … WinHTTP:12002". The bot now sets
  `authenticationSettings.msiEndpoint` to the Arc endpoint (`http://localhost:40342/metadata/identity/oauth2/token`)
  for Arc Windows, as it already did for Arc Linux. Confirmed on a Windows Server 2025 Arc machine:
  the extension went from Failed to Succeeded with exactly this setting.
- **Double-clicking "Add automation" or "Issue certificate" no longer creates duplicates.** The
  buttons are disabled while the request runs, and the API now rejects an identical automation
  (same certificate, resource and settings) with a `409` instead of storing it twice.
- **Redistribute no longer shows the previous attempt's error while it runs**, and reports the
  per-target result instead of always saying it succeeded when a target failed again.
- **Automations on the same resource are distributed one after the other** instead of in parallel.
  Two targets updating the same machine or gateway at once could conflict or overwrite each other's
  Key Vault extension settings, which made a redistribute fail until the automation was re-created.

---

## [1.1.0] - 2026-10-05

### Added

- **Key Vault access for every target type, one vault per target if you want.** Targets that read
  the certificate from Key Vault themselves now get that access from the deployment, using one rule
  for all of them: the bot's own (central) vault, plus **only** the `managedKeyVaults` vaults listed
  in that target's own `keyVaults`. A vault dedicated to one Application Gateway or API Management
  service is therefore never readable by another target.
  - **API Management and Container Apps** (the Managed Environment): new
    `"keyVaultIdentity": "system"` or `identityName`. This was a manual step before.
  - **AKS:** new `identityName` for the workload identity. This was a manual step before.
  - **Application Gateway:** `identityName` (see Fixed below), now limited to its own `keyVaults`.
  - **VMs and Arc machines:** `keyVaults` on top of the existing `principalId` grant.
  - **App Service and Front Door:** these read through tenant-wide Microsoft service principals,
    which `Deploy.ps1` grants the central vault plus the union of the sites' or profiles'
    `keyVaults`. **Front Door's Key Vault access was neither granted nor documented before.**
    `Deploy.ps1` now registers its service principal if the tenant doesn't have it yet, and warns
    with the manual commands if it isn't allowed to.

  `Deploy.ps1` now stops before deploying on an unknown vault name, `keyVaults` without an identity,
  or an invalid `keyVaultIdentity`. One module covers all identity-based targets
  (`Deployment/bot/modules/target_identity_keyvault_rbac.bicep`). It replaces the Application
  Gateway-only module and keeps the same role assignment names, so existing grants are updated,
  not duplicated. New guide: `Deployment/docs/setup/key-vault-access.md`.
- **API Management creates its own custom-domain CNAME.** On the first bind of a hostname, the
  bot now creates the CNAME from it to the service's default hostname
  (`<service>.azure-api.net`, or the portal/management/scm/developer host for those endpoints)
  when the hostname's DNS zone is one it manages. It works the same way as the App Service,
  Container Apps and Front Door auto-bind. Previously the CNAME was a manual step, and a missing
  one failed distribution with `CustomHostnameOwnershipCheckFailed`. Zone apexes, wildcards and
  zones the bot doesn't manage still need the record created by hand.
- **Automation page grouped by resource.** A resource that several certificates are pushed to is
  now one row, like an application on the Entra pages, instead of one row per certificate. This
  covers every target type: a Windows or Linux server with several sites or apps, an API
  Management service with several hostnames, a gateway with several listeners, and so on. The
  row lists the certificates and shows the most urgent status among them (e.g. "1 of 3
  failed"). Opening it lists each certificate with what it's used for on that resource (IIS site
  and hostname, services, API Management hostname, SSL certificate slot, Kubernetes secret) and
  its own actions, plus **Add certificate**, which prefills the resource. A server's legacy
  per-web-server automations (`*.iis`, `*.nginx`, `*.apache2`) group with its current ones. A **By resource / By automation** switch in the toolbar brings
  back the one-row-per-automation list. Each certificate is still its own automation underneath,
  so nothing about how they are stored or distributed changes.
- **Pick the target resource from a list.** When you add or edit an automation, the resource is
  now chosen from a dropdown instead of typing the subscription ID, resource group and name. The
  list shows the resources of the selected type that the bot's own identity has access to, which
  are the only ones it can distribute to anyway. It covers every subscription the bot can see and
  is read live from Azure, so a newly granted role shows up as soon as Azure applies it. The
  dropdown is always the primary control: with nothing to list it shows "No resources
  available", and an existing automation's resource that isn't listed appears as its current
  value. An **Enter manually** link still lets you type the values. Backed by a new
  `GET /api/azure-resources?type=<target type>` endpoint, which requires the same role as
  managing automations.
- **Scope is a dropdown** in the automation and Entra credential target dialogs. It lists the
  scopes you are a member of through the scope groups in Settings > Access Control, which are
  the only scopes the API accepts from you anyway. With no scope available, the field is
  disabled on "No scopes available" and can't be typed into. `GET /api/me` returns the list as
  `assignableScopes`.

### Changed

- **The Entra directory sync runs every 4 hours** (00:00, 04:00, 08:00, 12:00, 16:00 and 20:00 UTC)
  instead of once a night at 01:00 UTC. New App Registrations and Enterprise Applications, and
  ownership changes, now reach the Entra pages within hours instead of the next day.
- **Field help moved behind a "?" button.** The explanatory text under each form field now
  opens from a small "?" next to the field's label. Hovering shows it; clicking keeps it open
  until you click elsewhere or press Escape. This applies to about 60 fields across the
  certificate, automation, Entra, scope group, notification and settings forms. Messages that
  depend on the current state, such as errors, "No resources available" and links like **Enter
  manually**, stay visible under the field.
- **The Key Vault picker in "Add certificate" is now the first field** instead of being under
  Advanced settings. It is still only shown when the bot manages more than one vault.
- **Release zips are written to `Deployment/releases/`** instead of `Development/releases/`, next
  to the deployment scripts. `Development/Release.ps1` creates the folder and
  `Development/Upload.ps1` reads from it. If you have built zips in the old folder, move them
  over before running `Upload.ps1`.

### Fixed

- **Application Gateway distribution failed with `ApplicationGatewayKeyVaultSecretException`, and
  every SSL certificate on the gateway went to `Failed`.** With the `keyVaultReference` source
  (the default), the gateway reads the linked secret from the bot's Key Vault with its own
  user-assigned identity. That identity's "Key Vault Secrets User" grant was a manual step, and it
  was easy to miss on a gateway that already had certificates working from its own vault. The
  gateway checks every Key Vault-linked certificate on each update, so one unreadable secret
  rejected the whole update, including certificates from vaults it could read. The deployment now
  makes this grant itself: when a gateway's entry in `appgw.settings.json` sets `identityName`, that
  identity gets "Key Vault Secrets User" on the bot's own vault, plus any `managedKeyVaults` vault
  listed in that gateway's new `keyVaults` field
  (`Deployment/bot/modules/target_identity_keyvault_rbac.bicep`). It is never granted on a
  vault that isn't listed, so a vault dedicated to one target stays out of reach of the others.
  `Deploy.ps1` stops before deploying if a listed name isn't in `managedKeyVaults`. The same field already
  covered the bot's "Managed Identity Operator" grant. The Application Gateway setup guides
  (`access.md`, `requirements.md`, `troubleshooting.md`) are updated to match and now cover this
  error.
- **The 1.0.3 service desk features are back.** The 1.0.4 commit accidentally overwrote about 40
  files with their 1.0.2 versions: the service desk options, invoker and clients, the Settings
  page panels, their tests, and several docs (`README.md`, `Development/CHANGE.md`, the roadmap,
  the FAQ). The new provider clients from 1.0.3 remained, but what they depended on did not, so
  1.0.4 did not compile from source. All of those files are restored to their 1.0.3 versions, and
  everything 1.0.4 added on purpose is kept. Jira Service Management, Zendesk, Freshservice,
  Freshdesk, TOPdesk, Generic REST, ticket correlation and multiple service desks work again.
  Two logo files that 1.0.1 had removed and 1.0.4 re-added are removed again.
- Fixed relative links to `PROJECT.md`, `CHANGE.md` and `CHANGELOG.md` in the FAQ and the
  deployment-releases guide.

### Notes

- **If you already granted this role by hand, remove that assignment before redeploying.** The
  deployment creates its own assignment, and Azure rejects an identical second one with
  `RoleAssignmentExists`.
- Vaults the bot does not manage (not in `managedKeyVaults`) still need the grant made manually.
  See `Deployment/docs/setup/key-vault-access.md`.
- **Moving API Management, Container Apps, AKS, VMs or Arc to the automatic Key Vault grant?**
  Delete any `Key Vault Secrets User` assignment you made by hand for that identity on the same
  vault first, or the deployment fails with `RoleAssignmentExists`. App Service and Front Door are
  checked first and never conflict.
- Service desks configured on 1.0.3 need no changes: their settings were never removed, only the
  code that read them.

---

## [1.0.4] - 2026-09-29

### Added

- **A name for generated Entra client secrets.** An Entra credential target can set an optional
  secret name, up to 60 characters. The bot always appends the rotation date, so "Provisioning"
  becomes `Provisioning-2026-09-21` in the Entra portal's Description column. Left blank, it stays
  `Generated By AutoCertBot {date}`.
- **Elastic Premium hosting.** `hostingPlan` in `default.settings.json` selects Flex Consumption
  (the default, unchanged) or Elastic Premium (`EP1`–`EP3`) for the Function App. It applies to new
  deployments only: Azure cannot convert an existing Function App between the two plan families.
- **Application Gateways with an attached identity can be set up from settings.** A new
  `identityName` field in `appgw.settings.json` makes the deployment grant the bot "Managed
  Identity Operator" on the gateway's own identity. Without that role every distribution fails
  with `LinkedAuthorizationFailed`.

### Changed

- **The selected Entra secret lifetime is now applied.** Before 1.0.4 every generated secret got
  180 days whatever was selected. Now the selected lifetime goes to Entra as is, and it is saved
  with the target so it survives an edit.
- **Every distribution target has its own `requirements.md`** under `Deployment/docs/setup/` for
  the one-time manual steps on the target resource. These replace the per-target
  `installation.md` files and the shared `setup/requirements.md`.
- The Application Gateway guides now cover attaching the gateway's own identity, which must be in
  the same region as the gateway, and the `LinkedAuthorizationFailed` error.

### Removed

- The `Deployment/settings-old/` folder and `main.parameters.json-old`. These were backups of
  earlier settings.

### Known issues

- **1.0.4 does not compile from source, and it lost the 1.0.3 service desk features.** Fixed in
  1.1.0.

---

## [1.0.3] - 2026-09-14

### Added

- **Five new service desk systems**: Jira Service Management, Zendesk, Freshservice, Freshdesk and
  TOPdesk, alongside the existing ServiceNow and Zammad.
- **A Generic REST service desk** for anything not on that list: give it a path and a JSON body
  template with `{{subject}}`, `{{description}}` and `{{urgency}}` placeholders, and it opens
  tickets in any system that accepts an authenticated JSON POST. Substituted values are
  JSON-escaped, so a certificate name containing a quote cannot corrupt the request.
- **One ticket per problem, not one per occurrence.** A certificate that fails to renew every
  night now opens a single ticket: while it is open the same failure is suppressed, and the
  matching success event closes it again with a note explaining why. "Update available" is keyed
  on the release, so a new version raises one ticket rather than one per update check until
  somebody upgrades. Providers that cannot close a ticket leave it for a human; the record is
  still cleared, so the next failure is reported normally.
- **Several service desks can now be configured at once**, each with its own provider,
  credentials and event subset — the same way webhook targets and e-mail recipient groups
  already worked. Certificate failures can open a ticket in one system while everything else
  goes to another, instead of every event going to the single configured service desk.
- A **service desk provider catalog** now declares what each supported product needs configured —
  its fields, which of them are credentials, and how it authenticates. The Settings page renders
  each provider's form straight from that catalog, so a provider's own fields, base URL example
  and API documentation link appear when it is selected.
- An **authentication layer covering six schemes** — HTTP Basic, Zammad's static token,
  API-key-as-username, Zendesk's e-mail/token pair, bearer tokens, and OAuth2 client credentials
  with a cached access token — declared per provider rather than implemented per client.

### Changed

- The Settings page's **Service desk tickets** panel is now a list with add/edit/remove, matching
  the webhook target and DNS provider panels, instead of a single form. Credentials stay
  write-only: a configured one shows as "unchanged if left blank".
- Each service desk's credentials are stored in their **own application setting**
  (`AutoCert__ServiceDesk__<targetId>__<Field>`) rather than inline with the rest of its
  configuration, so an individual credential can be replaced with a Key Vault reference.
- Ticket delivery failures are now isolated **per service desk** — one unreachable system no
  longer stops the others from being told, and still never fails the certificate, credential or
  update operation that triggered it.

### Notes

- **Nothing needs reconfiguring.** A deployment configured before this release keeps working
  untouched: its existing settings are read as a single service desk and behave exactly as
  before. It appears in the Settings page as one entry, and editing or removing it converts it to
  the new format automatically, moving its credentials to their own settings.
- The pre-1.0.3 `serviceDesk` block on `PUT /api/settings` is still accepted for one release, so
  existing API callers keep working. New callers should use `serviceDeskTargetUpsert` /
  `serviceDeskTargetRemove`.
- **Ticket correlation stores its state in a new `ServiceDeskTickets` table** in the storage
  account the Entra credential registry already uses, so it needs no new deploy-time
  configuration. A deployment with no storage account configured opens a ticket for every event,
  exactly as before.
- Jira Service Management and TOPdesk need an instance-specific id to close a ticket (a workflow
  transition and a processing status respectively). Both are optional fields: leave them blank and
  tickets stay open for a human to finish.
- **Outbound traffic now reaches whichever service desk hosts you configure.** Deployments with a
  firewall allow-list need the new hosts added — see the enterprise firewall allow-list guide.

## [1.0.2] - 2026-09-11

### Added

- **Apache is now a supported distribution target on Windows**, alongside IIS. Windows targets
  follow the same model Linux already used: `azure.vm.windows` and `arc.windows` replace the
  per-web-server `*.windows.iis` types, and which services to update after each renewal — any of
  IIS and Apache2, or none at all — is a `services` parameter on the target. One machine running
  both is one registration. Existing `*.windows.iis` rows keep working untouched and can be edited
  to add Apache without being recreated.
- Apache targets take three optional settings: the Windows service name Apache is registered under
  (default `Apache2.4`), and where the full-chain and private-key PEM files are written. The
  defaults are per-certificate and stable across renewals — point `SSLCertificateFile` and
  `SSLCertificateKeyFile` at them once and never touch the vhost again, the same property the Linux
  targets get from the Key Vault extension's own symlink.

### Changed

- Windows distribution targets are registered against a single "Windows" type with service
  checkboxes, rather than a type that implied IIS and a separate "this machine runs IIS" toggle.

### Notes

- **Apache on Windows fetches the certificate from Key Vault itself**, using the machine's own
  managed identity, rather than reading the copy the Azure Key Vault VM extension places in
  `Cert:\LocalMachine\My`. That is forced, not preferred: the extension imports the private key as
  a CNG key with `CngExportPolicies.None` — verified on live Azure VMs, and not configurable
  through the extension's settings schema — so it can never be exported to the PEM file Apache's
  OpenSSL-based `mod_ssl` requires. The trust model is unchanged: the bot still never transmits
  certificate bytes, and this needs no access beyond the `Key Vault Secrets User` role the
  extension already requires. IIS is unaffected and still binds from the store.
- **Both native Azure VMs and Azure Arc-enabled machines are supported.** The agent script detects
  which it is running on and uses the matching managed-identity endpoint — the Azure VM IMDS
  endpoint, or Arc's Hybrid Instance Metadata Service, which additionally requires a
  challenge-response handshake against a file only local administrators can read. Detection is from
  the Connected Machine agent's own service rather than the `IDENTITY_ENDPOINT` environment
  variable, which a long-running parent process can predate.
- RSA certificates only on Apache targets — an EC certificate fails with an explicit message rather
  than writing an unusable key file.
- `httpd -k restart` recycles Apache's single child process on Windows, so in-flight connections
  can be dropped on each renewal. Briefer than a stop/start, but not zero-impact.

## [1.0.1] - 2026-09-11

### Added

- **Linux distribution targets can reload more than one web server.** `arc.linux` and
  `azure.vm.linux` replace the old one-target-type-per-web-server model: which of Nginx/Apache2 to
  reload after each renewal is now a `services` parameter on the target, so a single machine
  running both is one registration instead of two. Selecting no service at all is a valid state —
  the Azure Key Vault VM extension keeps the certificate up to date on its own and no `runCommand`
  runs. Existing registrations keep working untouched; the per-web-server target types still
  resolve to their single implied service, so no data migration is needed.

### Changed

- **Malmesater Cloud branding** across the web UI: a blue palette taken from the MC cloud logo,
  the logo's gradient as the nav band, and the product mark and favicons recolored to match.
- **The Add Certificate dialog pre-selects the first domain** (alphabetically) instead of opening
  on an empty "Select domain…" placeholder, and derives the certificate name and DNS provider from
  it immediately. A deployment with a single DNS zone can now issue an apex certificate without
  touching the form.
- **The ACME endpoint list is sorted alphabetically.** Sorted at runtime rather than by hand, so it
  stays ordered however entries are added.

### Fixed

- **Certificate issuance failed against any CA that doesn't use External Account Binding.** EAB
  credentials were the only thing that could produce an ACME account, so Let's Encrypt and most
  other public CAs — which don't use EAB — left the account list empty and failed every issuance
  with "No ACME account is configured", with no way to resolve it from the Settings page. An
  EAB-less account is now the default, and EAB is optional in both the API and the Settings UI. A
  CA that genuinely requires EAB still reports that accurately, from the directory's own
  `externalAccountRequired` flag.
- **Deleted automations reappeared after a deploy.** The registry wrote a target's last-run status
  back with an upsert, which re-created the row if the target had been deleted meanwhile —
  complete with its original id. Distribution orchestrations survive a restart, so a deploy woke
  the dehydrated ones, which polled and resurrected every target deleted while they were in
  flight. Status write-backs can no longer insert; a target deleted mid-distribution is now logged
  and skipped. The same fix applies to Entra credential targets, which had the identical bug.
- **A failed operation showed only "An error occurred while processing your request."** in the web
  UI. The real cause was left in Application Insights whenever the orchestration's error message
  came back empty. Failures now always carry a usable message, and a configuration problem the
  caller can act on — no ACME account, no endpoint, no contact e-mail — answers `400` with that
  message instead of a bare `500`.
- **`Upgrade.ps1` wrote duplicate `AutoCert__*` app settings.** A stale exclusion list let the same
  settings be appended a second time, which broke Flex Consumption deployments with a misleading
  "Azure Files" error.

## [1.0.0] - 2026-09-11

Initial public release.

- **Certificate lifecycle** — issues and renews ACME certificates (Let's Encrypt by default, any
  ACME v2 CA supported) via DNS-01, and stores them in Azure Key Vault: the deployment's own vault,
  or any number of additional pre-existing vaults it is configured to fully manage.
- **Distribution** — pushes each renewed certificate to registered targets with no operator
  intervention: Azure App Service, Front Door, Application Gateway, API Management, Container Apps,
  AKS, and Azure Arc-enabled or native Azure virtual machines on Linux and Windows.
- **Entra ID credential rotation** — rotates App Registration / Enterprise Application client
  secrets and certificate credentials on the same schedule, with a grace period.
- **Web UI** — certificate, automation and settings management behind Easy Auth, with an app-role
  model and optional scope groups.
- **Notifications** — webhook (Slack/Teams), e-mail, and service-desk (ServiceNow/Zammad)
  channels, plus compliance reporting into Log Analytics.
- **Deployment** — declarative Bicep, a preview/stable release channel model, and in-place updates
  from a published release package.
