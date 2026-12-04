# Feature: Notifications (webhooks, service desk tickets & e-mail)

Three independent outbound notification channels, shared by every other
feature in the repo that needs to tell someone something happened —
certificate issuance/renewal, distribution runs, Entra credential rotation,
and the daily update check all reuse the exact same three pipelines rather
than each having their own:

- **Webhooks** — posts a JSON message to Slack, Microsoft Teams, or any HTTP
  endpoint. Several **targets** can be configured at once, each with its own
  event subset (e.g. failures to one Teams channel, everything else to
  another). See "How it works" below.
- **Service desk tickets** — opens a ticket in ServiceNow or Zammad. See
  "Service desk ticketing" below.
- **Email** — sends an e-mail via Microsoft Graph `sendMail` or an SMTP
  relay, to one or more **recipient groups**, each with its own address list
  and event subset, all sent through the one shared provider/credentials.
  See "Email notifications" below.

All three channels are configured independently (different targets/provider,
different event subsets) and all fire for the same events, so you can enable
any combination — or neither. 

## Events

| Event | `WebhookEvents` flag | Raised by |
| --- | --- | --- |
| Certificate issued/renewed | `Completed` | `WebhookActivities` |
| Certificate issuance/renewal failed | `Failed` | `WebhookActivities` |
| An automation failed to update the certificate on its target (a machine, App Service, gateway, …) | `AutomationFailed` | `CertificateDistributionOrchestrator` → `WebhookActivities` |
| Entra ID credential rotated successfully | `CredentialRotated` | `EntraCredentialActivities` (see [../entra-credential-rotation/README.md](../entra-credential-rotation/README.md)) |
| Entra ID credential rotation failed | `CredentialRotationFailed` | `EntraCredentialActivities` |
| A newer released version is available — sent once per new version | `UpdateAvailable` | `Functions/Timer/CheckForUpdates.cs` |

`AutomationFailed` is sent once per failed automation target after a certificate has been issued,
renewed or distributed manually, with the target's name and the error the distributor reported
(shortened to 800 characters). A target that is fine again — it succeeded, or had nothing left to
do — closes the service desk ticket the failure opened. `Failed` is only about the certificate
itself: a certificate that renewed in Key Vault but could not be installed on a machine raises
`AutomationFailed`, not `Failed`.

Targets saved before `AutomationFailed` existed keep the events they had; edit the target and tick
the new event to receive it.

All events are on by default when adding a target; each target's own
`Events` flags decide which of the events above it actually receives.

## How it works

- **`WebhookOptions`** holds `Targets: IReadOnlyList<WebhookTarget>`
  (`Id`, `Endpoint`, `Events` flags, `PayloadType`, optional `Label`),
  populated from the `AutoCert__Webhook__TargetsJson` app setting (one
  JSON array, maintained by `AppSettingsService`'s add/edit/remove CRUD — see
  Configuration below). `EffectiveTargets` falls back to a single target
  built from the legacy scalar `Endpoint`/`Events`/`PayloadType` fields when
  no structured targets are configured yet, so pre-upgrade deployments keep
  working until the target is next edited. `PayloadType.Auto` sniffs the
  endpoint URL to pick Slack vs. Teams vs. a plain Generic JSON payload; it
  can also be pinned explicitly, per target.
- **`IWebhookPayloadBuilder`** has one `Build*` method per event, with three
  implementations — `SlackPayloadBuilder` (attachment + `color`/`fields`),
  `TeamsPayloadBuilder` (Adaptive Card `FactSet`), `GenericPayloadBuilder`
  (plain anonymous JSON object). Because each target can have its own
  payload type, the builder is resolved **per target** at send time via
  `IWebhookPayloadBuilderResolver` (wrapping `WebhookPayloadBuilderFactory`)
  rather than once at startup.
- **`WebhookInvoker`** has one `Send*EventAsync` method per event; each one
  filters `EffectiveTargets` down to the targets whose `Events` flags include
  that event, and POSTs to every matching target in parallel. Every feature
  that wants to notify calls the matching `Send*EventAsync` method — nothing
  constructs a payload, does the flag check, or knows about the target list
  itself.
- Adding a new event means: add a flag to `WebhookEvents`, add a `Build*`
  method to `IWebhookPayloadBuilder` (and all three implementations), add a
  `Send*EventAsync` method to `WebhookInvoker`, and update the test stubs in
  `tests/AutoCert.App.Tests/WebhookInvokerTests.cs`.

## Configuration

**Settings page (recommended):** open the web UI's Settings page →
**Notifications** category → **Webhook targets** — Add a target, paste its
URL (write-only once saved, like the EAB HMAC key: shows "unchanged if left
blank"), pick the payload format (`Auto`/`Slack`/`Teams`/`Generic`), and
check which events it should receive. Add as many targets as you need; each
is its own card with Edit/Remove. Saving doesn't restart the app by itself —
click "Restart service now" in the banner once you're done making changes,
same as every other Settings-page action.

**App settings (manual/ARM):** the target list is stored as one JSON app
setting — useful for scripted/ARM-parameter deployments:

| App setting | Purpose |
| --- | --- |
| `AutoCert__Webhook__TargetsJson` | JSON array of `{ id, endpoint, events, payloadType, label }` — `events`/`payloadType` are the numeric `WebhookEvents`/`WebhookPayloadType` enum values |
| `AutoCert__Webhook__Endpoint` / `__Events` / `__PayloadType` | Legacy single-target scalar fields, still read as a fallback single target when `TargetsJson` is absent |

A bare URL (no structured options) is still accepted for backward
compatibility with the original scalar `AutoCert__Webhook` setting.
Saving any target from the Settings page always migrates fully to
`TargetsJson` and removes the legacy scalar keys, so they can't shadow it.

## Service desk ticketing

An independent channel that opens a ticket for the same events as webhooks
(`Completed`, `Failed`, `AutomationFailed`, `CredentialRotated`,
`CredentialRotationFailed`, `UpdateAvailable`) — pick a different event subset than the webhook
channel if you only want tickets for failures, for example. Reuses the same
`WebhookEvents` flags enum for the event selection.

### Supported service desks

| Provider | Authentication | Closes tickets automatically |
| --- | --- | --- |
| Jira Service Management | E-mail + API token (Basic). Data Center: a personal access token | With a resolve transition ID configured |
| Zendesk | Agent e-mail + API token | Yes — set to *solved* |
| Freshservice | API key | Yes — set to *resolved* |
| Freshdesk | API key | Yes — set to *resolved* |
| TOPdesk | Operator login + application password | With a closed processing status ID configured |
| ServiceNow | Integration user + password | Yes — set to *resolved* |
| Zammad | API token, or username + password | Yes — set to *closed* |
| Generic REST (custom) | A header you supply verbatim | With a close path and body template configured |

**Generic REST** is the escape hatch for anything not listed: give it a path and
a JSON body template with `{{subject}}`, `{{description}}` and `{{urgency}}`
placeholders, and it posts tickets to any system that accepts an authenticated
JSON POST. Substituted values are JSON-escaped, so a certificate name containing
a quote cannot corrupt the request.

### One ticket per problem

Tickets are correlated rather than fired blindly, so a certificate that fails to
renew every night opens **one** ticket, not one per night:

- A failure event opens a ticket and remembers it. While that ticket is open,
  the same failure for the same certificate is suppressed.
- The matching success event clears the record and closes the ticket, adding a
  note explaining that AutoCert closed it. A provider that cannot close tickets
  (or is missing the status/transition id it needs) simply leaves the ticket for
  a human — the record is still cleared, so the next failure is reported.
- An automation failure is keyed on the automation target, so a machine that keeps failing
  opens one ticket however many renewals it misses, and the ticket closes when that target
  succeeds again. Another machine failing for the same certificate gets its own ticket.
- "Update available" is keyed on the release rather than the day, so a new
  version raises one ticket rather than one per update check until you upgrade.

Correlation state lives in a `ServiceDeskTickets` table in the same storage
account the Entra credential registry uses, so it needs no separate
configuration. A deployment with no storage account configured falls back to
opening a ticket for every event, exactly as the channel behaved before.

- **`ServiceDeskProviderCatalog`** declares what each supported product needs
  configured — its fields, which of them are credentials, and which
  authentication scheme it uses. The settings UI renders a provider's form
  straight from this, so adding a provider touches no UI or settings code.
- **`ServiceDeskOptions`** is bound from `AutoCert__ServiceDesk__*` app
  settings and exposes `EffectiveTargets`: the configured target list, or a
  single target synthesized from the legacy flat settings.
- **`IServiceDeskAuthenticator`** turns a target's credentials into an
  `Authorization` header according to the auth mode its provider declares
  (Basic, Zammad's static token, API-key-as-username, Zendesk's e-mail/token,
  bearer, or OAuth2 client credentials with a cached access token). One
  implementation for every provider.
- **`IServiceDeskClient`** has one implementation per provider, each supplying
  only its ticket path, body mapping, how to read a ticket id out of the
  response, and optionally how to close a ticket again — everything else
  (endpoint resolution, authentication, error handling) comes from
  `ServiceDeskClientBase`. Resolved per target by `IServiceDeskClientResolver`.
  Freshservice and Freshdesk share one client, since only their response shape
  differs.
- **`IServiceDeskTicketRegistry`** remembers which tickets are open, keyed by
  target and a correlation key such as `Failed|contoso-com`, so a recurring
  problem opens one ticket rather than one per occurrence. Table Storage-backed,
  with a no-op implementation when no storage account is configured.
- **`ServiceDeskInvoker`** mirrors `WebhookInvoker`: one `Send*EventAsync`
  method per event that builds a plain-text `ServiceDeskTicket`
  (subject/description/urgency) and fans it out to every configured target
  whose own event mask matches. Every call site that notifies via webhook
  (`WebhookActivities`, `EntraCredentialActivities`, `UpdateCheckService`)
  calls the matching `ServiceDeskInvoker` method alongside the
  `WebhookInvoker` one.
- Delivery failures (network errors, non-2xx responses) are logged and
  swallowed per target — a broken service desk integration never fails the
  underlying certificate/credential/update operation that triggered it, and
  never stops the other targets from being told.

**Settings page (recommended):** open the web UI's Settings page, go to
**Notifications**, and use the **Service desk tickets** panel. It lists every
configured service desk with its base URL and the events it opens tickets for,
and **Add service desk** opens a dialog that asks only for what the selected
provider actually needs — the fields come from the provider catalog, so each one
shows its own credentials, its own base URL example and a link to its API
documentation.

Each entry takes an optional name (e.g. "Zammad — failures"), a base URL, the
provider's fields, and the events it should open tickets for. Configure as many
as you need: a target only sees the events its own checkboxes select, so
failures can go to one system and everything else to another.

Credentials are write-only. They are never sent back to the browser, so a
configured one shows as `•••••••• (unchanged if left blank)` — leave the field
blank to keep it, or type a new value to replace it. Removing a service desk
deletes its credentials with it.

> A deployment configured before multiple service desks were supported appears
> here as a single entry named after its provider. Editing or removing it
> converts it to the current format automatically; leaving it alone is also
> fine, and it keeps working either way.

**App settings (manual/ARM):**

| App setting | Purpose |
| --- | --- |
| `AutoCert__ServiceDesk__Provider` | `None` (default), `ServiceNow`, or `Zammad` |
| `AutoCert__ServiceDesk__BaseUrl` | Instance base URL, e.g. `https://yourinstance.service-now.com/` or `https://yourinstance.zammad.com/` |
| `AutoCert__ServiceDesk__Username` | ServiceNow (or Zammad, if not using `ApiToken`) Basic auth username |
| `AutoCert__ServiceDesk__Password` | ServiceNow (or Zammad, if not using `ApiToken`) Basic auth password |
| `AutoCert__ServiceDesk__ApiToken` | Zammad HTTP Token auth (preferred over username/password) |
| `AutoCert__ServiceDesk__Group` | Zammad ticket group (default `Users`). Ignored by ServiceNow. |
| `AutoCert__ServiceDesk__RequesterEmail` | Zammad ticket "customer" (reporter) e-mail. Ignored by ServiceNow. |
| `AutoCert__ServiceDesk__Events` | Comma-separated subset of `Completed`, `Failed`, `AutomationFailed`, `CredentialRotated`, `CredentialRotationFailed`, `UpdateAvailable` |

### Multiple service desk targets

The flat settings above configure a single service desk and remain fully
supported — nothing needs reconfiguring. Alongside them, several service desks
can be configured side by side, each with its own provider, credentials and
event subset, the same way webhooks already support several targets:

| App setting | Purpose |
| --- | --- |
| `AutoCert__ServiceDesk__TargetsJson` | JSON array of targets: `{ "Id", "ProviderKey", "BaseUrl", "Events", "Label", "Fields" }`. Credentials are deliberately **not** stored here |
| `AutoCert__ServiceDesk__<targetId>__<Field>` | One credential for one target, e.g. `AutoCert__ServiceDesk__a1b2__ApiToken`. One secret per setting, so any of them can be swapped for a Key Vault reference |

`ProviderKey` is a key from the service desk provider catalog, served to the web
UI by `GET /api/settings` under `catalog.serviceDesks` along with the field list
each provider needs. `Fields` holds only that provider's **non-secret** fields
(Zammad's `Group` and `RequesterEmail`, ServiceNow's `Username`).

When both are present the target list wins, and the flat settings are ignored.
The first add/edit/remove through the settings page migrates a flat
configuration into an equivalent one-entry target list automatically, moving its
credentials to their own per-target settings and clearing the flat keys.

## Email notifications

An independent channel that sends a plain-text e-mail for the same events as
webhooks/service desk tickets, through one shared provider (Graph or SMTP),
to one or more **recipient groups** — each group has its own address list
and event subset, e.g. failures to one distribution list, everything else to
another. Recipients are a fixed address list configured in Settings — this
does *not* resolve Entra application/service principal owners dynamically;
that remains a possible future enhancement.

Two mutually-exclusive providers are supported (pick one):

- **Graph** — sends via `POST /users/{upn}/sendMail`, authenticated as the
  bot's own identity (the same `GraphServiceClient` used for Entra credential
  rotation — see [../entra-credential-rotation/README.md](../entra-credential-rotation/README.md)).
  Requires the `Mail.Send` Microsoft Graph **application** permission,
  admin-consented once for the tenant (the same one-time, tenant-wide
  az CLI-driven process documented in
  [../../setup/entra-id/requirements.md](../../setup/entra-id/requirements.md#1-grant-the-graph-permission-one-time-tenant-wide) for
  `Application.ReadWrite.OwnedBy` applies here — substitute the `Mail.Send`
  app role). Depending on your tenant's Exchange Online configuration you may
  also need an [application access policy](https://learn.microsoft.com/graph/auth-limit-mailbox-access)
  scoping the bot's app to only the sender mailbox configured below.
- **Smtp** — a plain SMTP AUTH relay client (`System.Net.Mail.SmtpClient`,
  STARTTLS via `SmtpUseSsl`) — works with any relay that accepts
  username/password client submission (an on-prem relay, Microsoft 365 SMTP
  AUTH client submission, SendGrid/similar SMTP endpoints, etc.). No Graph
  permission needed.

- **`EmailOptions`** holds the shared channel fields (`Provider`,
  `GraphSenderUserPrincipalName`, `SmtpHost`/`SmtpPort`/`SmtpUseSsl`/
  `SmtpUsername`/`SmtpPassword`/`SmtpFromAddress`) plus
  `RecipientGroups: IReadOnlyList<EmailRecipientGroup>` (`Id`, `Recipients`,
  `Events` flags, optional `Label`), populated from the
  `AutoCert__Email__RecipientGroupsJson` app setting (maintained by
  `AppSettingsService`'s add/edit/remove CRUD). `EffectiveRecipientGroups`
  falls back to a single group built from the legacy scalar
  `AutomationOwnerEmail`/`Events` fields when no structured groups are
  configured yet.
- **`IEmailSender`** has one implementation per provider — `GraphEmailSender`
  and `SmtpEmailSender` — selected by `EmailSenderFactory` based on
  `Provider`. Both take the recipient list as a `SendAsync` parameter now
  (rather than reading a single static `AutomationOwnerEmail` field), so the
  same sender/credentials can be reused across every recipient group.
- **`EmailInvoker`** mirrors `WebhookInvoker`/`ServiceDeskInvoker`: one
  `Send*EventAsync` method per event; each one filters
  `EffectiveRecipientGroups` down to the groups whose `Events` flags include
  that event, unions their recipients into one de-duplicated list, and sends
  a single e-mail through the configured `IEmailSender` (skipped entirely if
  no group matches). Every call site that notifies via webhook
  (`WebhookActivities`, `EntraCredentialActivities`, `UpdateCheckService`)
  calls the matching `EmailInvoker` method alongside the `WebhookInvoker` and
  `ServiceDeskInvoker` ones.
- Delivery failures are logged and swallowed — a broken e-mail channel never
  fails the underlying certificate/credential/update operation that
  triggered it.
- The backend refuses to enable a provider with zero recipient groups
  configured, and refuses to remove the last group while a provider is
  enabled — that combination would otherwise pass validation into a state
  where `IOptions<EmailOptions>.Value` throws on the very next restart.

**Settings page (recommended):** open the web UI's Settings page →
**Notifications** category — the **Email channel** card picks `Graph` or
`Smtp` and the sender/SMTP credentials (password is write-only, like the
webhook URL: shows "unchanged if left blank"); the **Email recipient
groups** card below it lists each group with Add/Edit/Remove — recipients
are entered via a chip/tag input, and each group checks which events it
should receive.

**App settings (manual/ARM):**

| App setting | Purpose |
| --- | --- |
| `AutoCert__Email__Provider` | `None` (default), `Graph`, or `Smtp` |
| `AutoCert__Email__RecipientGroupsJson` | JSON array of `{ id, recipients: string[], events, label }` — `events` is the numeric `WebhookEvents` enum value |
| `AutoCert__Email__AutomationOwnerEmail` / `__Events` | Legacy single-group scalar fields, still read as a fallback single recipient group when `RecipientGroupsJson` is absent |
| `AutoCert__Email__GraphSenderUserPrincipalName` | Graph: mailbox to send "from" (`Users[upn].SendMail`) |
| `AutoCert__Email__SmtpHost` | SMTP: relay host |
| `AutoCert__Email__SmtpPort` | SMTP: relay port (default `587`) |
| `AutoCert__Email__SmtpUseSsl` | SMTP: STARTTLS (default `true`) |
| `AutoCert__Email__SmtpUsername` | SMTP: AUTH username (optional if the relay allows anonymous submission) |
| `AutoCert__Email__SmtpPassword` | SMTP: AUTH password |
| `AutoCert__Email__SmtpFromAddress` | SMTP: `From:` address (defaults to `SmtpUsername` if not set) |

## Testing a target

Each webhook target, service desk and e-mail recipient group in **Settings → Notifications** has a
**Send test** button. It sends one real message through the saved target and shows what the other
end answered, so a wrong URL, token, group or mailbox permission shows up now rather than on the
night a certificate fails:

| Channel | What the test does |
| --- | --- |
| Webhook | Posts a short test message to the endpoint (Slack, Teams or generic format) and reports the HTTP status. The endpoint URL is never shown. |
| Service desk | Creates a ticket titled "AutoCert test ticket" and closes it again where the service desk allows it (the same close support the automatic closing uses). Otherwise it tells you to close it by hand. |
| E-mail | Sends a test e-mail to the group's recipients through the shared Graph or SMTP channel. |

The test uses the configuration the app is **running with**. Settings saved on the page only take
effect after a restart, so a target you have just added reports that it is not part of the running
configuration until you restart the app. Requires the `AutoCert.Admin` role, like saving settings.

A failed test is a normal answer, not an error: `POST /api/notifications/test` returns `200` with
`{ "ok": false, "message": "…" }`. See the [API reference](../../reference/api-reference.md).

## Code map

| Concern | Location |
| --- | --- |
| Options | `src/AutoCert.App/Options/WebhookOptions.cs` (incl. `WebhookTarget`), `src/AutoCert.App/Options/ServiceDeskOptions.cs`, `src/AutoCert.App/Options/EmailOptions.cs` (incl. `EmailRecipientGroup`) |
| Payload builders | `src/AutoCert.App/Notifications/*PayloadBuilder.cs`, `WebhookPayloadBuilderFactory.cs`, `IWebhookPayloadBuilderResolver.cs` |
| Dispatch | `src/AutoCert.App/Notifications/WebhookInvoker.cs`, `src/AutoCert.App/Notifications/ServiceDeskInvoker.cs`, `src/AutoCert.App/Notifications/EmailInvoker.cs` |
| Service desk provider catalog | `src/AutoCert.App/Settings/ServiceDeskProviderCatalog.cs` |
| Service desk clients | `src/AutoCert.App/Notifications/ServiceDeskClientBase.cs`, `IServiceDeskClientResolver.cs`, and one client each: `JiraServiceDeskClient.cs`, `ZendeskServiceDeskClient.cs`, `FreshworksServiceDeskClient.cs`, `TopdeskServiceDeskClient.cs`, `ServiceNowServiceDeskClient.cs`, `ZammadServiceDeskClient.cs`, `GenericRestServiceDeskClient.cs` |
| "Send test" button | `src/AutoCert.App/Notifications/NotificationTestService.cs`, `src/AutoCert.App/Functions/Http/SendNotificationTest.cs`, `src/AutoCert.App/ClientApp/src/composables/useNotificationTest.ts` |
| Service desk authentication | `src/AutoCert.App/Notifications/ServiceDeskAuthenticator.cs` |
| Service desk ticket correlation | `src/AutoCert.App/Notifications/IServiceDeskTicketRegistry.cs`, `src/AutoCert.App/Notifications/TableStorageServiceDeskTicketRegistry.cs` |
| Email senders | `src/AutoCert.App/Notifications/GraphEmailSender.cs`, `src/AutoCert.App/Notifications/SmtpEmailSender.cs`, `src/AutoCert.App/Notifications/EmailSenderFactory.cs` |
| Settings page read/write | `src/AutoCert.App/Services/AppSettingsService.cs` (webhook target and recipient group CRUD), `src/AutoCert.App/Models/NotificationSettings.cs`, `src/AutoCert.App/Models/ServiceDeskSettings.cs`, `src/AutoCert.App/Models/EmailSettings.cs` |
| Settings page UI | `src/AutoCert.App/ClientApp/src/views/SetupView.vue` (Notifications category), `src/AutoCert.App/ClientApp/src/views/setup/ServiceDeskTargetsPanel.vue`, `src/AutoCert.App/ClientApp/src/components/ServiceDeskTargetDialog.vue`, `WebhookTargetDialog.vue`, `EmailRecipientGroupDialog.vue`, `EmailChipListInput.vue` |
| Tests | `tests/AutoCert.App.Tests/WebhookInvokerTests.cs`, `tests/AutoCert.App.Tests/WebhookPayloadBuilderFactoryTests.cs`, `tests/AutoCert.App.Tests/ServiceDeskInvokerTests.cs`, `tests/AutoCert.App.Tests/ServiceDeskOptionsTests.cs`, `tests/AutoCert.App.Tests/EmailInvokerTests.cs`, `tests/AutoCert.App.Tests/EmailOptionsTests.cs`, `tests/AutoCert.App.Tests/AppSettingsServiceTests.cs` |
