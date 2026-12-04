# Feature: Certificate distribution

Pushes each issued/renewed certificate from the bot's Key Vault out to
registered target resources — Azure PaaS services and Azure Arc-enabled
servers — with no operator intervention. This is what turns "the bot has a
fresh certificate" into "the certificate is actually in use."

## What it does

After `CertificateIssuanceOrchestrator`/`CertificateRenewalSchedulerOrchestrator`
(see [../certificate-lifecycle/README.md](../certificate-lifecycle/README.md))
lands a new certificate in Key Vault, `CertificateDistributionOrchestrator`
fans out to every distribution target registered against that certificate
name and pushes the new certificate to each one via its `ICertificateDistributor`
implementation. A target can also be redistributed on demand (the
**Automation** page's "Redistribute" action), independent of a renewal.

## Target types shipped today

| Target type | Mechanism | Distributor |
| --- | --- | --- |
| Azure App Service | ARM `Microsoft.Web/certificates` + SNI binding | `AzureAppServiceDistributor` |
| Azure Front Door / CDN | ARM `Microsoft.Cdn/profiles/secrets` + custom domain TLS settings | `AzureFrontDoorDistributor` |
| Azure Application Gateway | ARM `Microsoft.Network/applicationGateways` + versionless Key Vault secret link (`keyVaultReference`, default) or direct PFX embed (`pfx`) | `AzureApplicationGatewayDistributor` |
| Azure API Management | ARM `Microsoft.ApiManagement/service` hostname configuration + versionless Key Vault secret link (`keyVaultReference`, default) or direct PFX embed (`pfx`) | `AzureApiManagementDistributor` |
| Azure Container Apps | ARM `Microsoft.App/managedEnvironments/certificates` + Container App `configuration.ingress.customDomains` binding — versionless Key Vault secret link (`keyVaultReference`, default) or direct PFX embed (`pfx`) | `AzureContainerAppsDistributor` |
| Azure Kubernetes Service (AKS) | Kubernetes API `SecretProviderClass` custom resource (Secrets Store CSI Driver) — this bot never touches TLS private key material; the CSI driver syncs the certificate itself | `AzureKubernetesDistributor` |
| Azure Virtual Machines Linux (Nginx / Apache2) | Azure Key Vault VM extension (`KeyVaultForLinux`) delivers the certificate; `Microsoft.Compute/virtualMachines/runCommands` deploys `agents/nginx/Reload-Cert.sh` or `agents/apache2/Reload-Cert.sh` to reload the web server | `AzureVirtualMachineLinuxDistributor` |
| Azure Virtual Machines Windows (IIS) | Azure Key Vault VM extension (`KeyVaultForWindows`) delivers the certificate; same run-command mechanism deploys `agents/windows-iis/Bind-Cert.ps1` when a site is configured | `AzureVirtualMachineWindowsDistributor` |
| Azure Arc Linux (Nginx / Apache2) | Azure Key Vault VM extension (`KeyVaultForLinux`) delivers the certificate; `Microsoft.HybridCompute/machines/runCommands` deploys `agents/nginx/Reload-Cert.sh` or `agents/apache2/Reload-Cert.sh` to reload the web server | `AzureArcLinuxDistributor` |
| Azure Arc Windows (IIS) | Azure Key Vault VM extension (`KeyVaultForWindows`) delivers the certificate; same run-command mechanism deploys `agents/windows-iis/Bind-Cert.ps1` when a site is configured | `AzureArcWindowsDistributor` |

Full detail on how each one actually works, what to set up on the target
itself, and auto-bind behavior/limitations lives in
[../../setup/](../../setup/README.md) — this file
is the shorter "how does the feature fit together" overview; that one is the
per-target reference.

## How it works

- **`DistributionTarget`** (in `AutoCert.Distribution`) is the
  persisted shape of a registration — target type, resource identifiers,
  the certificate name it's bound to, enabled/disabled, last-run status.
  Stored in Azure Table Storage via `IDistributionTargetRegistry` /
  `TableStorageDistributionTargetRegistry`.
- **`ICertificateDistributor`** is the per-target-type contract
  (`DistributeAsync(DistributionContext, ...)` → `DistributionResult`).
  `NullDistributor` exists purely as the no-op default/test double.
- **`CertificateDistributionOrchestrator`** + `DistributionActivities`
  (Durable Functions) fetch every enabled target for a certificate name,
  call the matching distributor **with a retry policy** (3 attempts, 10s
  base, 2.0 backoff) since these ARM/run-command calls are idempotent, and
  persist each target's last-run outcome.
- **Transient failures are retried.** A target that fails with an error that usually clears by
  itself — Azure answering 409 "still processing" (for example the Arc Key Vault extension still
  installing an earlier change), 429, 503 or 504 — is tried again after two minutes and, if it still
  fails, after five more. Any other failure is final straight away.
- **Failures are reported.** Once a target's final outcome is a failure, the `AutomationFailed`
  event goes to every webhook, e-mail group and service desk that has chosen it, and a target that
  is fine again closes the ticket the failure opened (see
  [../notifications/README.md](../notifications/README.md)). The log line for a skipped target
  says why it was skipped (`Distribution skipped. … Reason: …`).
- Custom-domain auto-bind (App Service / Front Door / Container Apps / API Management) provisions the DNS
  verification records itself against whichever DNS zone the bot has
  access to — see each target's setup guide under
  [../../setup/](../../setup/README.md) for exactly which cases it can and
  can't auto-bind.

## Owners

Each `DistributionTarget` carries an optional `Owners` list — free-text e-mail addresses of the
people/team responsible for that automation, entered manually (there's no directory to resolve
them against, unlike Entra ID Applications' owners — see
[../entra-credential-rotation/README.md](../entra-credential-rotation/README.md)). Entered via
the same `EmailChipListInput.vue` chip/tag input the Notifications settings page uses for e-mail
recipient groups, in the Add/Edit Automation dialog; shown in the Automation details drawer.
Purely informational today — the notification channels don't yet look these up when sending a
distribution failure/success message.

## Access this feature needs

Every target type needs an explicit, opt-in RBAC grant scoped to that one
resource — nothing is granted tenant/subscription-wide. See each target's
`access.md` under [../../setup/](../../setup/README.md) for the exact
role/scope per target type and the `Deployment/settings/default.settings.json` entries that
trigger each grant at deploy time.

## Code map

| Concern | Location |
| --- | --- |
| Distribution abstractions + per-target distributors | `src/AutoCert.Distribution/` |
| Target registry (Table Storage) | `src/AutoCert.Distribution/Registry/` |
| Orchestration | `src/AutoCert.App/Functions/Orchestration/CertificateDistributionOrchestrator.cs`, `DistributionActivities.cs` |
| HTTP API | `src/AutoCert.App/Functions/Http/GetDistributionTargets.cs`, `AddDistributionTarget.cs`, `UpdateDistributionTarget.cs`, `DeleteDistributionTarget.cs`, `RedistributeCertificate.cs` |
| Web UI | `src/AutoCert.App/ClientApp/src/views/AutomationView.vue` |
| Arc pull-fallback scripts | `agents/nginx/`, `agents/apache2/`, `agents/windows-iis/` |
