# Naming

All naming for the deployment is driven from **one file**: `Deployment/settings/naming.settings.json`.
`Deployment/infrastructure/main.bicep` loads it at compile time with `loadJsonContent(...)` and derives
every resource and resource-group name. You never need to change names in the
`.bicep` files or in the parameter files.

## Your naming file

`naming.settings.json` is your own git-ignored working copy. The first time you run `Deploy.ps1` it
is created from the tracked template `templates/naming.settings.example.json`, together with the
rest of your settings (see [Deployment settings files](configuration.md#deployment-settings-files)).
Set your own `customerPrefix`, `instance` and `environment` there before you deploy — the
template ships with example values (`contoso`, `01`, `t`), so a deployment made without editing it
would create resources named with that example prefix. `regionCode` ships as `auto`, which derives
the code from the region you deploy to.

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
- **shortWorkload** – shorter token for length-limited resources (Storage/Key Vault, max 24 chars). Keep it short (`aca`).
- **regionCode** – short region token embedded in the name. `auto` (the default) derives it from
  the `location` deployment parameter using
  [`regionCodes.json`](../../infrastructure/regionCodes.json): `sc` for swedencentral, `we` for
  westeurope, `ne` for northeurope, and so on. A region missing from that file gets the first three
  letters of its name. Or set 1–3 lowercase letters/digits yourself. It only affects names:
  `location` alone decides where the resources are deployed.
- **instance** – instance number, zero-padded two digits (`01`). See
  [Several instances](#several-instances-side-by-side).
- **environment** – `t` = test, `d` = dev, `p` = prod, or your own token of 1–4 lowercase
  letters/digits (`prod`, `qa`, `lab`).
- **separator** – what the parts are joined with (`-`).
- **suffix** – optional global ending, empty by default (not part of the standard convention, provided for edge cases).

### Exceptions

Two resource types deviate from the standard pattern:

| Resource | Pattern | Example |
| --- | --- | --- |
| Resource Group | `<cp>-rg-<purpose>[-<instance>]-<env>` (no workload/region) | `contoso-rg-aca-p` |
| Storage Account | `<cp>st<shortWorkload>[<instance>]<env><unique>` (lowercase, no dashes, no region) | `contosostacap4f2a1c` |

The `[<instance>]` part is left out for instance `01`, so deployments made before instances other
than `01` were supported keep their names.

If future resources are added that need a Private Endpoint or Diagnostic
Settings, follow the same broader convention used elsewhere in the organisation:

| Resource | Pattern | Example |
| --- | --- | --- |
| Private Endpoint | `<cp>-pe-<service>-<regionCode>-<instance>-<env>` | `contoso-pe-openai-sc-01-p` |
| Diagnostics | `diag-<resourceName>` | `diag-contoso-kv-acr-sc-01-p` |

Two special cases are handled automatically for length limits:

- **Storage accounts** are forced to lowercase, dashes are removed, and the name is capped at 24 characters.
- **Key Vault** names are capped at 24 characters. When a custom environment token longer than
  one letter would push the name past 24 characters, the workload token is dropped instead
  (`contoso-kv-we-03-prod` rather than a name with the environment cut off).

## Quick example

With these settings (`customerPrefix: "contoso"`, location `swedencentral` with
`regionCode: "auto"`, `environment: "p"`, unique = e.g. `a1b2c3`), the names become:

| Resource | Instance `01` | Instance `02` |
|---|---|---|
| Bot RG | `contoso-rg-aca-p` | `contoso-rg-aca-02-p` |
| Function App | `contoso-func-autocert-sc-01-p` | `contoso-func-autocert-sc-02-p` |
| App Service Plan | `contoso-plan-autocert-sc-01-p` | `contoso-plan-autocert-sc-02-p` |
| Bot Storage | `contosostacapa1b2c3` | `contosostaca02pa1b2c3` |
| Key Vault | `contoso-kv-aca-sc-01-p` | `contoso-kv-aca-sc-02-p` |
| App Insights | `contoso-appi-autocert-sc-01-p` | `contoso-appi-autocert-sc-02-p` |
| Log Analytics | `contoso-log-autocert-sc-01-p` | `contoso-log-autocert-sc-02-p` |
| Event Grid System Topic | `contoso-egst-autocert-sc-01-p` | `contoso-egst-autocert-sc-02-p` |
| User-Assigned Identity | `contoso-id-autocert-sc-01-p` | `contoso-id-autocert-sc-02-p` |
| Private endpoint subnet's NSG (Enterprise, when the deployment creates the subnet) | `contoso-nsg-autocert-pe-sc-01-p` | `contoso-nsg-autocert-pe-sc-02-p` |
| Private endpoint subnet's route table (same) | `contoso-rt-autocert-pe-sc-01-p` | `contoso-rt-autocert-pe-sc-02-p` |

The NSG and route table are created in the virtual network's resource group, not in the bot's. Their
abbreviations are `networkSecurityGroup` (`nsg`) and `routeTable` (`rt`) under `abbreviations`;
a `naming.settings.json` written before they existed uses those defaults.

## Several instances side by side

Each instance is a separate AutoCert with its own Function App, Key Vault, storage account,
monitoring and web UI; instances share nothing. Instance `01` uses the standard names. Any other
instance also gets the instance number in its resource group and storage account name, so it never
lands in instance `01`'s resource group or shares its storage account (and with it the target
registry).

- **Portal ("Deploy to Azure"):** pick the instance in the **Instance** list (01–10).
- **`Deploy.ps1`:** set `naming.instance` (e.g. `"02"`). Keep one settings folder per instance,
  with `default.settings.json`'s `bot.resourceGroup` / `bot.functionAppName` filled in for that
  instance (`Upgrade.ps1` does this), so the app-settings check before a redeploy reads the right
  Function App.

## Common changes

- **Change the customer prefix on everything:** set `naming.customerPrefix` (e.g. `"con"`) → `con-func-...`, `con-rg-...`.
- **Switch environment:** set `naming.environment` to `t`, `d`, `p` or your own token.
- **Deploy a second instance side-by-side:** set `naming.instance` (e.g. `"02"`), see above.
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
