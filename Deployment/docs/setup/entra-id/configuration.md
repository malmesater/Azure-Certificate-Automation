# Entra ID Credential Rotation — Configuration

## Registering Applications for Rotation

### Via Web UI (Recommended)

1. Open the web UI → **Entra ID Applications** page (or **App Proxies**, depending on object type)
2. You should see all apps in your tenant
3. For apps owned by the bot: a checkmark appears in the **Owned by bot** column (see
   [Requirements](requirements.md#2-add-the-bot-as-an-owner-of-each-object-to-manage-per-object)
   if it isn't)
4. Click on an app to expand it
5. Click **+ Add rotation** to register a credential for rotation

### Manual Registration via API

```http
POST /api/entra/credentials
Content-Type: application/json
Authorization: Bearer <token>

{
  "applicationId": "xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx",
  "credentialType": "ClientSecret",
  "rotationEnabled": true,
  "certificateId": "autocert-example-com-cert"
}
```

`credentialType` is `"ClientSecret"` or `"Certificate"`; `certificateId` only applies to the
`Certificate` type (an existing Key Vault certificate, e.g. one issued by the bot's own ACME
client).

Other endpoints:

```http
GET /api/entra/credentials?applicationId=<app-id>
POST /api/entra/credentials/{applicationId}/{credentialId}/rotate
GET /api/operations/{operationId}
```

## Directory Sync

A timer (`SyncEntraDirectory`, every 4 hours at 00:00, 04:00, 08:00, 12:00, 16:00 and 20:00 UTC) refreshes a persisted, tenant-wide snapshot of
every App Registration/Enterprise Application — this is what the Entra ID Applications/App Proxies
pages actually read from (falling back to a live Graph call only if the snapshot is still empty,
e.g. right after first deploy, before the first sync has run). This means:

- A newly-created application/service principal shows up as "Not managed by AutoCertBot" within
  4 hours of being created, not instantly.
- Once the bot (or the reader app, if configured) can see it and its ownership changes, the badge
  flips automatically on the next sync — no manual refresh/re-registration needed.

**Triggering it manually** — e.g. right after granting/removing ownership on an object, instead of
waiting up to 4 hours for the next run. `SyncEntraDirectory` is a plain timer with no HTTP trigger of
its own, so it's invoked through the Azure Functions
[admin API](https://learn.microsoft.com/azure/azure-functions/functions-manually-run-non-http),
authenticated with the Function App's master key:

```powershell
$rg  = "<resource-group>"
$app = "<function-app-name>"

$masterKey = az functionapp keys list --name $app --resource-group $rg --query masterKey -o tsv

az rest --method POST `
  --uri "https://$app.azurewebsites.net/admin/functions/SyncEntraDirectory_Timer" `
  --skip-authorization-header `
  --headers "x-functions-key=$masterKey" "Content-Type=application/json" `
  --body '{}'
```

> `--skip-authorization-header` is required — this endpoint authenticates via the
> `x-functions-key` header above, not Azure AD, and `az rest` otherwise tries to attach its own AAD
> bearer token for a resource it can't derive from an arbitrary `*.azurewebsites.net` URL.
> `--body` must be an empty JSON object `{}`, not `{ "input": "" }` — a `TimerTrigger` function
> can't bind a `TimerInfo` from an arbitrary string; sending `{ "input": "" }` returns a plain
> `400 Bad Request` with no body, easy to mistake for an auth/key problem.
> `--body` uses a **single-quoted** PowerShell string deliberately — `\"` is not an escape
> sequence in PowerShell, so a double-quoted body gets split into multiple arguments and `az rest`
> fails with `unrecognized arguments`.

Returns no body on success (HTTP `202 Accepted`) — check the Function App's logs (or reload the
Entra ID Applications/App Proxies pages a few seconds later) to confirm the snapshot refreshed. The
same pattern works for any other timer-triggered function by swapping the function name (e.g.
`RotateEntraCredentials_Timer`, `RenewCertificates_Timer`).

## See Also

- [Requirements](requirements.md) — Graph permission and ownership grants required before rotation will succeed
- [`troubleshooting.md`](troubleshooting.md) — gotchas and how to revoke access
- [Entra ID Credential Rotation (application)](../../../../Development/docs/applications/entra-credential-rotation.md) — credential lifecycle, Key Vault storage naming (internal)
