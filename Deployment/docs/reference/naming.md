# Naming

All naming for the deployment is driven from **one file**: `Deployment/settings/naming.settings.json`.
`Deployment/infrastructure/main.bicep` loads it at compile time with `loadJsonContent(...)` and derives
every resource and resource-group name. You never need to change names in the
`.bicep` files or in the parameter files.

## Your naming file

`naming.settings.json` is your own git-ignored working copy. The first time you run `Deploy.ps1` it
is created from the tracked template `templates/naming.settings.example.json`, together with the
rest of your settings (see [Deployment settings files](configuration.md#deployment-settings-files)).
Set your own `customerPrefix`, `regionCode` and `environment` there before you deploy — the
template ships with example values (`contoso`, `sc`, `t`), so a deployment made without editing it
would create resources named with that example prefix.

The file must stay in `Deployment/settings/`: `loadJsonContent` is resolved relative to the
template at compile time, and the Bicep templates under `Deployment/infrastructure/` reach it as
`../settings/naming.settings.json`.

## Naming convention

Resources are named according to the company convention:

```
<customerPrefix>-<abbreviation>-<workload>-<regionCode>-<instance>-<environment>
```

- **customerPrefix** – short customer/organisation code (e.g. `contoso`). Mandatory, included in every name.
- **abbreviation** – per resource type, from `abbreviations` (`func`, `kv`, `st` ...).
- **workload** – workload token for readable names (`autocert`).
- **shortWorkload** – shorter token for length-limited resources (Storage/Key Vault, max 24 chars). Keep it short (`acr`).
- **regionCode** – short region token embedded in the name (`sc` = swedencentral). Independent of the `location` deployment parameter, which controls the actual Azure region.
- **instance** – instance number, zero-padded two digits (`01`).
- **environment** – single-letter token: `t` = test, `d` = dev, `p` = prod.
- **separator** – what the parts are joined with (`-`).
- **suffix** – optional global ending, empty by default (not part of the standard convention, provided for edge cases).

### Exceptions

Two resource types deviate from the standard pattern:

| Resource | Pattern | Example |
| --- | --- | --- |
| Resource Group | `<cp>-rg-<purpose>-<env>` (no workload/region/instance) | `contoso-rg-bot-p` |
| Storage Account | `<cp>st<shortWorkload><env><unique>` (lowercase, no dashes, no region/instance) | `contosostacrp4f2a1c` |

If future resources are added that need a Private Endpoint or Diagnostic
Settings, follow the same broader convention used elsewhere in the organisation:

| Resource | Pattern | Example |
| --- | --- | --- |
| Private Endpoint | `<cp>-pe-<service>-<regionCode>-<instance>-<env>` | `contoso-pe-openai-sc-01-p` |
| Diagnostics | `diag-<resourceName>` | `diag-contoso-kv-acr-sc-01-p` |

Two special cases are handled automatically for length limits:

- **Storage accounts** are forced to lowercase, dashes are removed, and the name is capped at 24 characters.
- **Key Vault** names are capped at 24 characters.

## Quick example

With these settings (`customerPrefix: "contoso"`, `regionCode: "sc"`,
`instance: "01"`, `environment: "p"`, unique = e.g. `a1b2c3`), the names become:

| Resource | Name |
|---|---|
| Bot RG | `contoso-rg-bot-p` |
| Function App | `contoso-func-autocert-sc-01-p` |
| App Service Plan | `contoso-plan-autocert-sc-01-p` |
| Bot Storage | `contosostacrpa1b2c3` |
| Key Vault | `contoso-kv-acr-sc-01-p` |
| App Insights | `contoso-appi-autocert-sc-01-p` |
| Log Analytics | `contoso-log-autocert-sc-01-p` |
| Event Grid System Topic | `contoso-egst-autocert-sc-01-p` |
| User-Assigned Identity | `contoso-id-autocert-sc-01-p` |

## Common changes

- **Change the customer prefix on everything:** set `naming.customerPrefix` (e.g. `"con"`) → `con-func-...`, `con-rg-...`.
- **Switch environment:** set `naming.environment` to `t`, `d`, or `p`.
- **Deploy a second instance side-by-side:** set `naming.instance` (e.g. `"02"`).
- **Change an abbreviation:** e.g. change `abbreviations.functionApp` from `func` to `fn`.
- **Deterministic names across environments:** set `uniqueSeed` to a fixed string instead of `"auto"`.
- **Global suffix:** set `naming.suffix` (e.g. `"v2"`).
- **Which resources get a unique suffix:** edit the `appendUniqueTo` list (only `storageAccount` by default, per convention).

## Check the names before deploying

`Deployment/infrastructure/main.bicep` exposes `derivedBotResourceNames` as an output. Run a what-if to
see the actual names without deploying:

```bash
az deployment sub what-if \
  --location swedencentral \
  --template-file Deployment/infrastructure/main.bicep \
  --parameters Deployment/settings/main.parameters.json
```

## Requirements

Uses `loadJsonContent`, user-defined functions (`func`), and lambda functions
(`filter`/`join`) — all supported in modern Bicep CLI versions. Run
`az bicep upgrade` if you're on an older install.
