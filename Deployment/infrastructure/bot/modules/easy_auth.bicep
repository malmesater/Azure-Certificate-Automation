targetScope = 'resourceGroup'

@description('Name of the EXISTING Function App to configure App Service Authentication ("Easy Auth") on.')
param functionAppName string

@description('Entra ID (Azure AD) tenant ID of the app registration fronting the web UI. See Deployment/Pre-install.ps1 / docs/setup/enterprise/app-roles.json for how to create it (shared by both deployment modes since Phase 40 Part 1, despite the folder name).')
param tenantId string

@description('Entra ID application (client) ID of the same app registration.')
param clientId string

@description('Additional accepted token audiences beyond the client ID itself and its api://<clientId> App ID URI form.')
param allowedAudiences string[] = []

resource functionApp 'Microsoft.Web/sites@2025-03-01' existing = {
  name: functionAppName
}

// App Service Authentication v2, Entra ID provider only, unified across both deployment modes
// (Phase 40 Part 1). The bot's own web UI is served by this same Function App
// (Functions/Http/StaticPage.cs's catch-all route, AuthorizationLevel.Anonymous), so client and
// API are the same origin and the same app registration — this uses Easy Auth's own
// server-managed session cookie, not a bearer-token/MSAL model. `login.tokenStore.enabled: true`
// below persists the session so the SPA's ordinary fetch calls stay authenticated after the
// initial `/.auth/login/aad` sign-in completes. The SPA never acquires its own token —
// `ClientApp`'s `api/client.ts` just redirects the browser (not a fetch) to `/.auth/login/aad` on
// a 401 and lets the platform do the rest. This is also Microsoft's own recommended shape for a
// same-origin SPA + API — earlier revisions of this file assumed an MSAL bearer-token flow that
// was never actually implemented in the SPA.
//
// unauthenticatedClientAction MUST be 'AllowAnonymous', not 'Return401': Easy Auth's
// requireAuthentication applies at the PLATFORM level, in front of every route including the
// anonymous static-page catch-all that serves the SPA shell itself — there is no way to exclude
// just that route. 'Return401' therefore blocks the very first unauthenticated `GET /`
// before the SPA's own JS (the thing that's supposed to notice a 401 from an API call and
// redirect to sign-in) ever loads, leaving the browser stuck on a bare platform 401 page with no
// way to reach `/.auth/login/aad` (confirmed live, 2026-09-08 — see CHANGE.md). 'AllowAnonymous'
// lets every request through; the application itself already does the right thing without any
// change needed — every HTTP function checks `User.Identity?.IsAuthenticated` first and returns
// `Unauthorized()` (401) when there's no session at all, `Forbid()` (403) when there's a session
// but the caller lacks the role (see e.g. Functions/Http/GetSettings.cs) — so `client.ts`'s
// redirect-on-401 logic still fires correctly, just from the app's own 401 instead of the
// platform's.
//
// The six application-level authorization roles this unlocks (Services/AppRoleService.cs;
// AutoCert__RequireAppRoles is set alongside this by azuredeploy.bicep's app settings)
// are enforced by the app itself, not by Easy Auth — Easy Auth only proves WHO the caller is,
// not WHAT they may do.
// No client secret is configured (registration.clientSecretSettingName is deliberately omitted).
// `az deployment ... what-if` against a live Function App echoes a
// `clientSecretSettingName: "MICROSOFT_PROVIDER_AUTHENTICATION_SECRET"` default in its resolved
// state even though this template never sets one — that appears to be an inert resource-provider
// default (preflight validation does not reject the omission, and nothing ever populates that app
// setting), but has not been confirmed against a live deployment. If sign-in ever fails asking for
// a client secret, see docs/setup/enterprise/README.md's authentication troubleshooting entry.
resource authSettings 'Microsoft.Web/sites/config@2025-03-01' = {
  parent: functionApp
  name: 'authsettingsV2'
  properties: {
    platform: {
      enabled: true
    }
    globalValidation: {
      requireAuthentication: true
      unauthenticatedClientAction: 'AllowAnonymous'
    }
    identityProviders: {
      azureActiveDirectory: {
        enabled: true
        registration: {
          // The v2.0 (Microsoft identity platform) issuer, matching new app registrations'
          // default "accessTokenAcceptedVersion" — drop the trailing '/v2.0' if the app
          // registration was deliberately configured for v1.0 tokens instead. Built from
          // environment().authentication.loginEndpoint rather than a hardcoded
          // login.microsoftonline.com host so this still resolves correctly in a sovereign cloud
          // (Azure China, Azure Government) — see Infrastructure/AzureEnvironment.cs for the same
          // sovereign-cloud awareness on the application side.
          openIdIssuer: '${environment().authentication.loginEndpoint}${tenantId}/v2.0'
          clientId: clientId
        }
        validation: {
          defaultAuthorizationPolicy: {
            // No group/role-based Easy Auth-level gate beyond "is this a valid token for this
            // app registration" — the six app roles above are the actual authorization boundary,
            // checked in application code so a 403 carries a specific, loggable reason instead
            // of an opaque platform-level rejection.
            allowedApplications: []
          }
          // The client ID form covers a token requested for the app's own default scope; the
          // api://<clientId> form covers one requested against an explicit custom scope (see
          // Deployment/Pre-install.ps1, which exposes one). Extra audiences (e.g.
          // a separately-registered native/mobile client sharing this API) are appended.
          allowedAudiences: concat([clientId, 'api://${clientId}'], allowedAudiences)
        }
      }
    }
    login: {
      tokenStore: {
        // Required (Phase 40 Part 1): this is what persists the session after
        // `/.auth/login/aad` completes, so the SPA's ordinary same-origin fetch calls stay
        // authenticated afterwards without ever handling a token themselves.
        enabled: true
      }
    }
    httpSettings: {
      requireHttps: true
    }
  }
}
