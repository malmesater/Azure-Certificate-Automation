# Entra ID Credential Rotation — Requirements

One-time, manual prerequisites for Entra ID credential rotation — things this deployment cannot
automate, because they require tenant-level administrative authority this deployment doesn't have
(granting a Graph API permission is itself a privileged operation). Complete this page **before**
registering an application for rotation on the web UI.

This is the mirror image of the RBAC pages for other targets: it covers what the **tenant/objects
themselves** need, which the bot never can grant itself.

## Finding the Bot's Identity

Every grant below targets the bot's Function App identity. By default that's a
**system-assigned** identity:

```powershell
az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv
```

If a **user-assigned** identity was configured instead (Enterprise deployment mode, or
`Deployment/settings/naming.settings.json`), use that identity's `principalId` instead — every command
below is the same either way, just pointed at a different principal.
`--assignee-principal-type ServicePrincipal` on the manual commands works for both cases.

## Quick Start — Automated: `Deployment/settings/resources/entraid.settings.json`

If `Application.ReadWrite.OwnedBy` is already granted and admin-consented for the bot (step 1
below is a **one-time, tenant-wide** grant — if any object already shows "Managed by AutoCertBot"
in the app, it's done), the easiest way to add a new App Registration or App Proxy to manage is to
list it in [`Deployment/settings/resources/entraid.settings.json`](../../../settings/templates/resources/entraid.settings.example.json)
and redeploy:

```jsonc
{
  "applications": [
    { "applicationId": "<application-client-id>", "displayName": "optional label" }
  ]
}
```

`Deployment/Deploy.ps1` resolves each `applicationId` to its application object id and runs the
equivalent of `az ad app owner add` for you on every deploy — skipping (not re-granting, not
removing) anything the bot is already an Owner of, and warning rather than failing the whole
deployment if a particular entry can't be resolved or granted. It also automatically adds the bot
as Owner of two of its own supporting app registrations this way, with nothing to list: the
optional Entra reader app (`default.settings.json`'s `entraReaderApp`, when configured), and — for
an `-Enterprise` deployment — the Easy Auth app registration
(`enterprise.settings.json`'s `authentication.clientId`). This covers **App Registrations only**
(which, per the trap noted below, is almost everything including App Proxy apps) — a genuinely
external/multi-tenant **Enterprise Application** (service principal with no matching application
object in this tenant) still needs the manual `az rest` command in step 2.

Don't want to wait for a redeploy for a one-off addition? Run the same thing by hand:

```powershell
$botObjectId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

# Almost everything — including App Proxy apps — is classified as an App Registration under the
# hood. Use the application object id, not the appId/client id or the service principal id.
az ad app owner add --id <application-object-id> --owner-object-id $botObjectId
```

The object should show as "Managed by AutoCertBot" on the next sync. If you only have a service
principal (Enterprise application) object id, or aren't sure which type you're dealing with, see the
quick reference table in step 2 below for the right command.

**First time setting this up?** Continue reading from step 1.

## 1. Grant the Graph Permission (One-Time, Tenant-Wide)

**Permission:** `Application.ReadWrite.OwnedBy` (application permission — app-only/daemon consent,
not a delegated/user permission).

**Why this one and not `Application.ReadWrite.All`:** `OwnedBy` only lets the bot write to objects
it's already an `Owner` of (see step 2 below) — it can still *read/list* every application and
service principal in the tenant (same as `Application.Read.All` would allow), but a compromised or
buggy bot can't silently rewrite credentials on objects nobody added it to.
`Application.ReadWrite.All` would work too, but grants unconditional write access to every app
registration in the tenant — deliberately not used here.

**Manual grant** (requires Global Administrator or Privileged Role Administrator — this can't be
scripted from inside the bot itself, since granting an app-only Graph permission is itself a
privileged operation):

```powershell
$botObjectId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

$graphSpId = az ad sp show --id 00000003-0000-0000-c000-000000000000 --query id -o tsv
$appRoleId = az ad sp show --id 00000003-0000-0000-c000-000000000000 --query "appRoles[?value=='Application.ReadWrite.OwnedBy'].id" -o tsv

$body = @"
{
  "principalId": "$botObjectId",
  "resourceId": "$graphSpId",
  "appRoleId": "$appRoleId"
}
"@

# Out-File -Encoding utf8 always writes a UTF-8 byte-order mark (BOM), on both Windows
# PowerShell and PowerShell 7+ — Graph's JSON parser rejects a body that starts with one,
# failing with "Valid JSON content expected". WriteAllText never emits a BOM.
[System.IO.File]::WriteAllText("$PWD/body.json", $body)

az rest --method POST --uri "https://graph.microsoft.com/v1.0/servicePrincipals/$botObjectId/appRoleAssignments" --body "@body.json"
```

Equivalently, in the Entra admin center: **Enterprise applications** → the bot's app →
**Permissions** → **Grant admin consent**, after adding `Application.ReadWrite.OwnedBy` as an
application permission on the bot's app registration's **API permissions** blade.

### 1a. (Optional) Grant `User.Read.All` to Show Owners' Names

The Entra ID Applications/App Proxies pages show each object's **Owners** — the people/team set
as `Owner` on it in Entra ID itself (see [../../features/entra-credential-rotation/README.md](../../features/entra-credential-rotation/README.md)).
The list call that fetches applications/service principals only ever gets back each owner's raw
object id — Microsoft Graph doesn't return `displayName`/`mail` from that call no matter how it's
asked — so resolving them into a readable name needs one extra, batched Graph call
(`POST /directoryObjects/getByIds`) that requires its own permission:

**Permission:** `User.Read.All` (application permission), admin-consented on **whichever identity
does the tenant-wide listing** — the bot's own identity by default, or the reader app if step 3
below is configured instead.

```powershell
$botObjectId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

$graphSpId = az ad sp show --id 00000003-0000-0000-c000-000000000000 --query id -o tsv
$appRoleId = az ad sp show --id 00000003-0000-0000-c000-000000000000 --query "appRoles[?value=='User.Read.All'].id" -o tsv

$body = @"
{
  "principalId": "$botObjectId",
  "resourceId": "$graphSpId",
  "appRoleId": "$appRoleId"
}
"@

[System.IO.File]::WriteAllText("$PWD/body.json", $body)

az rest --method POST --uri "https://graph.microsoft.com/v1.0/servicePrincipals/$botObjectId/appRoleAssignments" --body "@body.json"
```

**This is optional** — skipping it doesn't break anything else. Owners still show up, just
falling back to their raw object id instead of a name.

## 2. Add the Bot as an Owner of Each Object to Manage (Per Object)

**Why:** even with the Graph permission above, `addPassword`/`removePassword` on a specific
application or service principal returns `403 Forbidden` unless the caller is an `Owner` of that
specific object. This is the actual per-object opt-in — there is no config file entry for it,
because ownership *is* the grant.

**Quick reference — which command do I need?**

| What you have | What to run |
| --- | --- |
| App Registration object id | `az ad app owner add` |
| Service principal id, but object is a custom app (App Proxy, in-house app) | Resolve `appId` → application object id, then `az ad app owner add` |
| Service principal id of a genuinely external/multi-tenant app | `az rest POST .../servicePrincipals/.../owners` |

In practice almost everything — including App Proxy apps created from the Enterprise applications
blade — falls in the first two rows and ends up using `az ad app owner add`. See
[App Registration vs. Enterprise Application](#app-registration-vs-enterprise-application--why-it-still-matters)
below if you're not sure which row applies, or if a rotation keeps failing with 403 after adding
ownership.

**App Registration** (application object) — use its object id, not its appId/client id:

```powershell
az ad app owner add --id <application-object-id> --owner-object-id $botObjectId
```

**Enterprise Application** (service principal) — `az ad sp owner add` doesn't exist, so use Graph
REST instead. Building the body as a file avoids two PowerShell/Windows traps: `"@odata.id"` being
parsed as the splatting operator in an inline string, and `az.cmd`'s argument re-quoting corrupting
inline JSON on Windows.

Find the Service Principal Object ID first:

```powershell
az ad sp show --id <Service Principal App ID> --query "{spObjectId:id, appId:appId, displayName:displayName}" -o table
```

```powershell
$body = @{
    "@odata.id" = "https://graph.microsoft.com/v1.0/directoryObjects/$botObjectId"
} | ConvertTo-Json -Compress

$bodyFile = "$PWD/owner-body.json"
[System.IO.File]::WriteAllText($bodyFile, $body)   # avoids the BOM Out-File adds

az rest --method POST `
  --uri "https://graph.microsoft.com/v1.0/servicePrincipals/<service-principal-object-id>/owners/`$ref" `
  --headers "Content-Type=application/json" `
  --body "@$bodyFile"
```

Equivalently, in the Entra admin center: App registrations (or Enterprise applications) → the
target object → **Owners** → **Add owners** → search for the bot's Function App name.

### App Registration vs. Enterprise Application — why it still matters

Every App Registration your tenant owns has a matching service principal, and Graph's `appId` (not
`id`/object id) is what ties them together. The bot classifies a `servicePrincipal` as an
"Enterprise Application" only when its `appId` does not match any application object this tenant
owns — i.e. genuinely external/multi-tenant apps, or ones whose local registration lives in a
different tenant. Such objects are not visible or manageable from the web UI at all, since there is no
dedicated Enterprise Applications page (any rotation registration already created for one keeps
being evaluated by the daily sweep).

Adding the bot as an Owner on an application object does **not** automatically make it an owner of
the matching service principal, or vice versa — Graph tracks ownership on each object
independently. Run the correct command for the object type the bot actually needs to write to.

**Trap:** apps created via "Enterprise applications → New application" (e.g. On-premises
application / App Proxy) are classified as **App Registrations**, not Enterprise Applications.
Unlike a genuine external/multi-tenant app, these always get both an application object and a
`servicePrincipal` object in this tenant with the same `appId` — so the dedup rule above always
routes them to the Entra ID Applications/App Proxies pages instead. If you add the bot as Owner on
the service principal for one of these, the badge will never flip to "Managed by AutoCertBot" and
rotation will keep failing 403 — the bot only reads/writes the **application object's** owners for
anything it classifies as an App Registration.

**Fix:** run `az ad app owner add --id <application-object-id> --owner-object-id $botObjectId`
against the object's application id instead. If the Enterprise applications blade only gave you
the service principal's object id, look up the matching application object id via its shared
`appId`:

```powershell
$appId = az ad sp show --id <service-principal-object-id> --query appId -o tsv
$appObjectId = az ad app show --id $appId --query id -o tsv
```

## 3. (Optional) Use a Dedicated Reader App Instead of Step 1

Step 1 requires a Global/Privileged Role Administrator to admin-consent
`Application.ReadWrite.OwnedBy` on the bot's own managed identity — some tenants can't (or don't
want to) do that right away. As an alternative bootstrap path, create a **separate, dedicated app
registration** used only for read-only Graph listing:

1. Create a new app registration (any name, e.g. `AutoCertBot Reader`).
2. Grant it the Microsoft Graph **application** permission `Application.Read.All` and
   admin-consent it (same admin-consent requirement as step 1, but scoped to a brand-new app with
   no write access at all). Also grant `User.Read.All` on this app instead of the bot's own
   identity if you want owner names resolved (see [step 1a](#1a-optional-grant-userreadall-to-show-owners-names))
   — whichever identity does the listing is the one that needs it.
3. Generate a client secret for it.
4. Put its **Tenant ID** and **Application (client) ID** in
   [`Deployment/settings/default.settings.json`](../../../settings/templates/default.settings.example.json)'s
   `entraReaderApp` section (non-secret), and the **client secret value** in
   `Deployment/settings/main.parameters.json`'s `entraReaderAppClientSecret` parameter (git-ignored — never put
   a secret in `default.settings.json`).
5. Redeploy. The secret is written into the bot's own Key Vault as
   `entra-reader-app-client-secret`, and the app reads it from there — it's never stored anywhere
   else.

When configured, this reader app is used for **every** tenant-wide Graph listing call (the Entra ID
Applications/App Proxies pages, and the daily directory sync — see
[`configuration.md`](configuration.md)) instead of the bot's own identity. The
bot's own identity is still the **only** identity ever used to write credentials
(`addPassword`/`removePassword`) — the reader app can only read. Leaving both fields empty (the
default) skips this entirely and falls back to step 1's grant. Once
`Application.ReadWrite.OwnedBy` is later admin-consented on the bot's own identity, the bot
automatically starts reporting objects it now owns as "Managed by AutoCertBot" on the next daily
sync, whether or not the reader app is still configured.

**Bonus, unrelated to reading:** whenever `entraReaderApp` is configured, `Deployment/Deploy.ps1` also
adds the bot's identity as an Owner of the reader app registration itself on every deploy (see the
Quick Start above) — purely so the reader app shows up as "Managed by AutoCertBot" and could have
its own client secret rotated by the bot later, if that's ever wired up. It changes nothing about
how the reader app is used for reads today.

## 4. (Optional) Rotate Credentials in a Separate ("Sub-") Tenant

Everything above assumes the objects being rotated live in the **same** Entra ID tenant this bot is
deployed into. Some setups also need to rotate secrets/certificates on objects in a **different**
tenant — e.g. a tenant with a separate Entra ID External Tenant for public-facing services.

Unlike the reader app above (read-only, same tenant), the sub-tenant app needs to both **read and
write** in its own tenant — the same `Application.ReadWrite.OwnedBy` permission and the same
per-object `Owner` grant as steps 1–2 above, just set up entirely within the sub-tenant instead:

**Already have an app or service principal in the sub-tenant?** You don't need to create a new one
— resolve its ids and skip ahead to whichever step below it's still missing:

```powershell
az login --tenant <sub-tenant-id> --allow-no-subscriptions
$subAppClientId = "<existing-app-client-id>"          # the app's Application (client) ID
$subAppObjectId = az ad app show --id $subAppClientId --query id -o tsv
$subSpObjectId  = az ad sp show  --id $subAppClientId --query id -o tsv   # empty if no SP exists yet in this tenant
```

- No service principal yet for this app in the sub-tenant? Create one (step 1's second half):
  `$subSpObjectId = az ad sp create --id $subAppClientId --query id -o tsv`.
- Not sure whether `Application.ReadWrite.OwnedBy` (step 2) is already granted and consented? Check
  rather than re-granting blind:
  ```powershell
  $appRoleId = az ad sp show --id 00000003-0000-0000-c000-000000000000 --query "appRoles[?value=='Application.ReadWrite.OwnedBy'].id" -o tsv
  az rest --method GET --uri "https://graph.microsoft.com/v1.0/servicePrincipals/$subSpObjectId/appRoleAssignments" --query "[?appRoleId=='$appRoleId']"
  ```
  A non-empty result means step 2 is already done — skip straight to step 3, using the
  `$subSpObjectId` you just resolved. An empty result means it's missing (or was granted but never
  admin-consented) — run step 2 below.
- Already know both are done? Go straight to step 3 and use your resolved `$subSpObjectId` in place
  of the one step 1 would have created.

```powershell
# 1. Log in to the sub-tenant separately — this cannot reuse the home tenant's az session
az login --tenant <sub-tenant-id> --allow-no-subscriptions

$app = az ad app create --display-name "Automation Certificate Bot Integration" --query "{appId:appId, id:id}" -o json | ConvertFrom-Json
$subAppObjectId = $app.id
$subAppClientId = $app.appId

# Create the matching service principal (required before it can be assigned app roles or ownership)
$subSp = az ad sp create --id $subAppClientId --query "{id:id}" -o json | ConvertFrom-Json
$subSpObjectId = $subSp.id
```

```powershell
# 2. Grant Application.ReadWrite.OwnedBy and admin-consent it — performed by a sub-tenant admin
$graphSpId = az ad sp show --id 00000003-0000-0000-c000-000000000000 --query id -o tsv
$appRoleId = az ad sp show --id 00000003-0000-0000-c000-000000000000 --query "appRoles[?value=='Application.ReadWrite.OwnedBy'].id" -o tsv

$body = @"
{
  "principalId": "$subSpObjectId",
  "resourceId": "$graphSpId",
  "appRoleId": "$appRoleId"
}
"@
[System.IO.File]::WriteAllText("$PWD/body.json", $body)
az rest --method POST --uri "https://graph.microsoft.com/v1.0/servicePrincipals/$subSpObjectId/appRoleAssignments" --body "@body.json"
```

```powershell
# 3. Add it as an Owner of each application/service principal in the sub-tenant to be rotated
$ManagedApp = "<application-or-service-principal-object-id-in-subtenant>"

# Same hashtable + ConvertTo-Json pattern as step 2 above — a here-string with "@odata.id" on the
# same line as the opening @" breaks PowerShell's parser (it reads "@ as a here-string terminator),
# and ConvertTo-Json also sidesteps the BOM Out-File would add
$ownerBody = @{
    "@odata.id" = "https://graph.microsoft.com/v1.0/directoryObjects/$subSpObjectId"
} | ConvertTo-Json -Compress
[System.IO.File]::WriteAllText("$PWD/ownerBody.json", $ownerBody)

# Enterprise Application (service principal)
az rest --method POST --uri ("https://graph.microsoft.com/v1.0/servicePrincipals/$ManagedApp/owners" + '/$ref') --headers "Content-Type=application/json" --body "@ownerBody.json"

# App Registration (application object) — or just use the shortcut below
az rest --method POST --uri ("https://graph.microsoft.com/v1.0/applications/$ManagedApp/owners" + '/$ref') --headers "Content-Type=application/json" --body "@ownerBody.json"

# Equivalent shortcut for the application-object case
az ad app owner add --id $ManagedApp --owner-object-id $subSpObjectId
```

Verify: `az rest --method GET --uri "https://graph.microsoft.com/v1.0/servicePrincipals/$ManagedApp/owners"` — `$subSpObjectId` should appear in the returned owners list.

```powershell
# 4. Generate a client secret for it
$subAppClientSecret = az ad app credential reset --id $subAppClientId --query password -o tsv
```

Record `$subTenantId`, `$subAppClientId`, and `$subAppClientSecret` — these three values are what
the bot (running in its home tenant) uses to authenticate as the sub-tenant app via the client
credentials flow, rather than through its own managed identity, whenever it needs to rotate secrets
on objects in the sub-tenant.

When configured, objects from the sub-tenant are merged into the same Entra ID Applications/App
Proxies pages as the home tenant — distinguished by a **Tenant** column. Ownership ("Managed by
AutoCertBot") is checked independently per tenant. Leaving all three fields empty (the default)
skips this entirely. Only **one** sub-tenant is supported at a time.

> **Adding a new app later?** `$subSpObjectId` doesn't persist between sessions — look it up again
> instead of repeating step 1:
> ```powershell
> az login --tenant <sub-tenant-id> --allow-no-subscriptions
> $subSpObjectId = az ad sp show --id <sub-app-client-id> --query id -o tsv
> ```
> Always sanity-check the result is a non-empty GUID before using it — an empty value produces a
> syntactically valid-looking JSON body that Graph rejects with the same generic
> `Request_ResourceNotFound` as a wrong tenant or wrong object id.
>
> Always confirm your CLI session is actually in the sub-tenant first:
> `az account show --query tenantId -o tsv`.
>
> **Use `$subSpObjectId`, never `$botObjectId`** (the home-tenant bot identity from steps 1–2), as
> the owner being added here — reusing the wrong variable produces a Graph error like *"The
> reference target 'Application_\<guid\>' of type 'Application' is invalid for the 'owners'
> reference"*, meaning the GUID resolved to an **application** object rather than a **user or
> service principal** (only those two types can own another object in Graph).

Once these are in place, continue to [`configuration.md`](configuration.md) to register
applications for rotation.

## See Also

- [Setup Guide](README.md) — what rotation does and the two grants it needs
- [Setup Guides Index](../README.md) — all distribution targets
