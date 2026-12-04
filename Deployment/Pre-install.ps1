<#
.SYNOPSIS
  Creates (or updates) the Entra ID app registration that authenticates the web UI via App
  Service Authentication ("Easy Auth") — same script for both the standard and `-Enterprise`
  deployment paths (Phase 40 Part 1) — see docs/getting-started/azure-setup.md (standard) /
  docs/setup/enterprise/README.md (Enterprise).

.DESCRIPTION
  Bicep cannot create Entra ID app registrations or app roles (they are Microsoft Graph objects,
  not ARM resources), so this is a manual, one-time (per tenant) prerequisite for
  `Deployment/Deploy.ps1`, run with or without `-Enterprise` — the app registration it produces is
  identical either way.

  This script:
    - Creates the app registration if one with the given -DisplayName doesn't already exist, or
      re-uses/updates the existing one (safe to re-run).
    - Loads the 6 app roles from docs/setup/enterprise/app-roles.json (shared by both deployment
      modes despite the folder name) — their ids are FIXED in that file rather than left to Graph
      to generate, so re-running this script (or hand-editing a role's description later) never
      changes a role's id and therefore never orphans an existing role assignment.
    - Sets identifierUris to `api://<appId>`, the audience Easy Auth validates access tokens
      against by default (see modules/easy_auth.bicep's allowedAudiences).
    - Sets groupMembershipClaims to 'SecurityGroup', so ID tokens carry the caller's Entra
      security-group object IDs as an ordinary 'groups' claim (Phase 40 Part 2's scoping reads
      this) — harmless if Part 2's scope groups are never configured.
    - Optionally registers Easy Auth's own callback URI
      (`https://<hostname>/.auth/login/aad/callback`) under the **Web** platform, when
      -FunctionAppHostname is supplied. This is a Web redirect URI, not a Single-Page Application
      one, even though the web UI is a SPA — Easy Auth's `/.auth/login/aad` sign-in redeems the
      authorization code server-side (App Service's own backend), which Entra only permits for a
      Web-platform redirect URI; a SPA-platform one is for a public client's own client-side PKCE
      exchange, which this app never does (no MSAL, see modules/easy_auth.bicep's comment).
    - Creates the app's service principal — required before any app role can be assigned to a
      user or group, and before admin consent can be granted. An application object alone is not
      enough.
    - Sets appRoleAssignmentRequired = true on the service principal, so nobody without one of
      the 6 roles assigned can even sign in (SEC-04).
    - Assigns app roles to whichever Entra Security Groups are listed in
      Deployment/settings/securitygroups.settings.json's roleAssignments — the automated equivalent of
      Entra admin center -> Enterprise applications -> this app -> Users and groups. This file is
      empty by default (harmless, this step is then a no-op): this deployment cannot create
      security groups itself (naming conventions vary per organisation, and creating them may need
      a directory role this script's caller does not have), so an Entra admin creates/identifies
      the groups first and pastes their Object IDs into that file. Safe to leave empty forever and
      keep assigning roles by hand instead.
    - Prints the tenant ID and client ID to paste into whichever settings file matches your
      deployment mode: Deployment/settings/default.settings.json's authentication section (standard)
      or Deployment/settings/enterprise.settings.json's (Enterprise).

  What this script deliberately does NOT do, because they need a human decision or a directory
  role this script cannot assume it has:
    - Create the Entra Security Groups referenced in securitygroups.settings.json, or assign roles
      to individual users — both are authorization decisions only your organisation can make. See
      docs/getting-started/azure-setup.md / docs/setup/enterprise/README.md for where to do either
      by hand instead.
    - Grant admin consent — depending on your tenant's settings, a user may be able to consent to
      their own sign-in, or a Global Administrator / Privileged Role Administrator may need to
      grant it tenant-wide.

.PARAMETER DisplayName
  Display name for the app registration. Defaults to 'AutoCert API'. Change this if you're
  registering more than one (e.g. one per environment).

.PARAMETER FunctionAppHostname
  The deployed Function App's default hostname (e.g.
  contoso-func-autocert-sc-01-p.azurewebsites.net — find it with
  `az functionapp show --name <name> --resource-group <rg> --query defaultHostName -o tsv`),
  used to register Easy Auth's own Web-platform callback redirect URI
  (`https://<hostname>/.auth/login/aad/callback`). Omit this on a first run before the bot is
  deployed; re-run the script with it once you know the hostname. Existing redirect URIs on the
  app are preserved, not replaced.

.PARAMETER AppRolesFile
  Path to the app roles manifest. Defaults to docs/setup/enterprise/app-roles.json.

.PARAMETER SecurityGroupsFile
  Path to the security-group role-assignment list. Defaults to
  Deployment/settings/securitygroups.settings.json. An Entra admin who cannot run the rest of this
  script (e.g. it was handed off to them just to create app roles/groups) can still run this
  script again later, from any machine with Graph access, purely to apply role assignments once
  the file is filled in — re-running is always safe.

.EXAMPLE
  .\Deployment\Pre-install.ps1

.EXAMPLE
  .\Deployment\Pre-install.ps1 -FunctionAppHostname contoso-func-autocert-sc-01-p.azurewebsites.net
#>

[CmdletBinding()]
param(
    [string]$DisplayName = 'AutoCert API',
    [string]$FunctionAppHostname,
    [string]$AppRolesFile = (Join-Path $PSScriptRoot 'docs/setup/enterprise/app-roles.json'),
    [string]$SecurityGroupsFile = (Join-Path $PSScriptRoot 'settings/securitygroups.settings.json')
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path $AppRolesFile)) {
    throw "App roles manifest not found: $AppRolesFile"
}

$appRolesManifest = @(Get-Content $AppRolesFile -Raw | ConvertFrom-Json)

# -----------------------------------------------------------------------------
# 1. Find or create the app registration.
#
# `az ad app list --display-name` matches with a Graph startswith() filter, not an exact match —
# filtering client-side afterwards avoids picking up an unrelated app whose name happens to start
# the same way, and catches the (rare, but possible — Entra does not enforce displayName
# uniqueness) case of more than one app already sharing this exact name.
# -----------------------------------------------------------------------------

Write-Host "==> Looking for an existing app registration named '$DisplayName'" -ForegroundColor Cyan

$candidatesJson = az ad app list --display-name $DisplayName -o json
$candidates = @(($candidatesJson | ConvertFrom-Json) | Where-Object { $_.displayName -eq $DisplayName })

if ($candidates.Count -gt 1) {
    throw "Found $($candidates.Count) app registrations named '$DisplayName' — ambiguous. Resolve this manually (rename or delete the extras in the Entra admin center) before re-running this script. App IDs: $(($candidates | ForEach-Object { $_.appId }) -join ', ')"
}

$existing = if ($candidates.Count -eq 1) { $candidates[0] } else { $null }

if ($existing) {
    $appId = $existing.appId
    $objectId = $existing.id
    Write-Host "    Found existing app registration (appId $appId). Updating it." -ForegroundColor DarkGray
}
else {
    Write-Host "==> Creating app registration '$DisplayName'" -ForegroundColor Cyan

    $created = az ad app create --display-name $DisplayName --sign-in-audience AzureADMyOrg --app-roles "@$AppRolesFile" -o json | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or -not $created) { throw 'az ad app create failed.' }

    $appId = $created.appId
    $objectId = $created.id
    Write-Host "    Created (appId $appId)." -ForegroundColor DarkGray
}

# -----------------------------------------------------------------------------
# 2. identifierUris + groupMembershipClaims + (optionally) Easy Auth's own Web redirect URI, in
#    one Microsoft Graph PATCH.
#
# Not done via `az ad app update`'s --set: nested property paths like web.redirectUris are prone
# to the same shell-escaping fragility documented throughout docs/setup/entra-id/requirements.md, which is why every
# Graph write in this repository builds the body as a file first instead. One PATCH, one file, no
# quoting surprises on Windows.
# -----------------------------------------------------------------------------

$existingRedirectUris = @()
if ($existing -and $existing.web -and $existing.web.redirectUris) {
    $existingRedirectUris = @($existing.web.redirectUris)
}

$body = [ordered]@{
    # Stable across re-runs: $appId never changes once the app exists, whether this run created
    # it or found it, so this is always a no-op PATCH on a re-run with no -FunctionAppHostname.
    identifierUris = @("api://$appId")
    # Surfaces the caller's Entra security-group object IDs as a 'groups' claim in the ID token —
    # EasyAuthClaimsPrincipalParser already passes arbitrary claims through unchanged, so this
    # needs no application-side parsing change. Consumed by Phase 40 Part 2's scope-group
    # mapping; harmless (an extra, unused claim) if that feature is never configured. Tenants
    # where a caller belongs to more than ~150-200 groups get a distributed claim instead of an
    # inline array — a known limitation, not handled by this script or Part 2.
    groupMembershipClaims = 'SecurityGroup'
    # Always resets the SPA platform to empty: an earlier revision of this script mistakenly
    # registered the site root here instead of Easy Auth's own callback under Web (see below) —
    # this app has no MSAL/client-side PKCE flow at all, so nothing should ever occupy this.
    # Clearing it cleans up that stray entry automatically on the next run against an old app.
    spa = @{ redirectUris = @() }
}

if ($FunctionAppHostname) {
    # This MUST be the Web platform, not SPA, even though the web UI is a SPA: Easy Auth's own
    # `/.auth/login/aad` sign-in redeems the authorization code server-side (App Service's own
    # backend), which Entra only accepts for a Web-platform redirect URI — a SPA-platform one is
    # for a public client's own browser-side PKCE exchange, which this app never performs
    # (confirmed live, 2026-09-08: registering it as SPA left the server-side exchange failing
    # silently; registering the exact same URI as Web fixed sign-in immediately).
    $newRedirectUri = "https://$FunctionAppHostname/.auth/login/aad/callback"
    # Existing redirect URIs are preserved (e.g. a dev hostname registered on an earlier run) —
    # Graph replaces the whole array on PATCH, so an accidental overwrite here would silently
    # break sign-in for whichever environment isn't in this run's -FunctionAppHostname.
    $body.web = @{
        redirectUris = @($existingRedirectUris + $newRedirectUri | Sort-Object -Unique)
    }
}
elseif ($existingRedirectUris.Count -gt 0) {
    # Re-sending unchanged is harmless but pointless — only include web.redirectUris in the PATCH
    # body when there is something new to say.
    $body.web = @{
        redirectUris = $existingRedirectUris
    }
}

$bodyJson = $body | ConvertTo-Json -Depth 10
$bodyFile = Join-Path $PSScriptRoot '.app-registration-body.json'

# Out-File -Encoding utf8 always writes a UTF-8 byte-order mark (BOM), on both Windows PowerShell
# and PowerShell 7+ — Graph's JSON parser rejects a body that starts with one, failing with
# "Valid JSON content expected". WriteAllText never emits a BOM.
[System.IO.File]::WriteAllText($bodyFile, $bodyJson)

try {
    Write-Host "==> Setting identifierUris, groupMembershipClaims$(if ($FunctionAppHostname) { ', and Easy Auth Web redirect URI' })" -ForegroundColor Cyan
    az rest --method PATCH --uri "https://graph.microsoft.com/v1.0/applications/$objectId" --body "@$bodyFile"
    if ($LASTEXITCODE -ne 0) { throw 'Setting identifierUris/groupMembershipClaims/redirect URI failed.' }
}
finally {
    Remove-Item $bodyFile -Force -ErrorAction SilentlyContinue
}

if (-not $FunctionAppHostname -and $existingRedirectUris.Count -eq 0) {
    Write-Warning 'No -FunctionAppHostname given, and no Easy Auth redirect URI is registered yet. Re-run this script with -FunctionAppHostname once the bot is deployed, or add it manually: Entra admin center -> App registrations -> this app -> Authentication -> Add a platform -> Web -> https://<function-app-hostname>/.auth/login/aad/callback'
}

# -----------------------------------------------------------------------------
# 3. Keep app roles in sync on an existing registration too. Safe to do unconditionally: Graph
#    replaces the whole appRoles collection on each PATCH, and every role's id is fixed in
#    docs/setup/enterprise/app-roles.json rather than server-generated, so re-sending the same file
#    never changes an id an existing assignment depends on.
# -----------------------------------------------------------------------------

if ($existing) {
    Write-Host "==> Syncing app roles from $AppRolesFile" -ForegroundColor Cyan
    az ad app update --id $appId --app-roles "@$AppRolesFile"
    if ($LASTEXITCODE -ne 0) { throw 'Syncing app roles failed.' }
}

# -----------------------------------------------------------------------------
# 4. Service principal — required before any app role can be assigned to a user or group, and
#    before admin consent can be granted. The application object created above is not enough on
#    its own.
# -----------------------------------------------------------------------------

Write-Host '==> Ensuring a service principal exists' -ForegroundColor Cyan

az ad sp show --id $appId -o none 2>$null
if ($LASTEXITCODE -ne 0) {
    az ad sp create --id $appId | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'az ad sp create failed.' }
    Write-Host '    Created.' -ForegroundColor DarkGray
}
else {
    Write-Host '    Already exists.' -ForegroundColor DarkGray
}

# -----------------------------------------------------------------------------
# 5. Require an app role assignment to sign in at all (SEC-04). Without this, Entra lets any user
#    in the tenant obtain a token for the app — RequireAppRoles only decides what an already-signed-in
#    user with no roles can *do* (nothing, once RequireAppRoles defaults to true), but leaves them
#    able to reach the sign-in page and see a 401/403 rather than being turned away by Entra itself.
#    A single boolean on the service principal, safe to set unconditionally on every run.
# -----------------------------------------------------------------------------

Write-Host '==> Requiring an app role assignment to sign in' -ForegroundColor Cyan
az ad sp update --id $appId --set appRoleAssignmentRequired=true -o none
if ($LASTEXITCODE -ne 0) { throw 'Setting appRoleAssignmentRequired failed.' }

# -----------------------------------------------------------------------------
# 6. Assign app roles to the Entra Security Groups listed in securitygroups.settings.json, in
#    place of doing it by hand in the Entra admin center. This deployment cannot create the
#    groups themselves (see that file's own _comment), so this step only ever consumes Object IDs
#    an Entra admin already put there — it is a no-op (roleAssignments defaults to []) until they
#    do. Idempotent: existing assignments are read first via Graph and never re-sent.
# -----------------------------------------------------------------------------

$roleAssignments = @()
if (Test-Path $SecurityGroupsFile) {
    $securityGroupsSettings = Get-Content $SecurityGroupsFile -Raw | ConvertFrom-Json
    $roleAssignments = @($securityGroupsSettings.roleAssignments)
}

$assignedCount = 0
if ($roleAssignments.Count -gt 0) {
    Write-Host "==> Applying $($roleAssignments.Count) security-group role assignment(s) from $SecurityGroupsFile" -ForegroundColor Cyan

    $spObjectId = az ad sp show --id $appId --query id -o tsv
    if ($LASTEXITCODE -ne 0 -or -not $spObjectId) { throw 'Could not resolve the service principal object ID.' }

    $existingAssignmentsJson = az rest --method GET --uri "https://graph.microsoft.com/v1.0/servicePrincipals/$spObjectId/appRoleAssignedTo?`$top=999" -o json
    if ($LASTEXITCODE -ne 0) { throw 'Could not list existing app role assignments.' }
    $existingAssignments = @(($existingAssignmentsJson | ConvertFrom-Json).value)

    foreach ($assignment in $roleAssignments) {
        $label = if ($assignment.displayName) { $assignment.displayName } else { $assignment.groupObjectId }

        if (-not $assignment.groupObjectId -or -not $assignment.role) {
            throw "Invalid entry in $SecurityGroupsFile (near '$label'): both groupObjectId and role are required."
        }

        # Retired roles (isEnabled: false, e.g. RevokeCertificate merged into
        # CertificateContributor) are excluded here on purpose: they still exist in the manifest
        # (Graph rejects deleting a role with live assignments) but must never be newly assigned.
        $activeRoles = $appRolesManifest | Where-Object { $_.isEnabled -ne $false }

        $matchingRole = $activeRoles | Where-Object {
            $_.value -eq $assignment.role -or $_.value -eq "AutoCert.$($assignment.role)" -or $_.displayName -eq $assignment.role
        } | Select-Object -First 1
        if (-not $matchingRole) {
            $validRoles = ($activeRoles | ForEach-Object { $_.value -replace '^AutoCert\.', '' }) -join ', '
            throw "Unknown or retired role '$($assignment.role)' in $SecurityGroupsFile (near '$label'). Valid roles: $validRoles."
        }

        $alreadyAssigned = $existingAssignments | Where-Object {
            $_.principalId -eq $assignment.groupObjectId -and $_.appRoleId -eq $matchingRole.id
        }
        if ($alreadyAssigned) {
            Write-Host "    Already assigned: $label -> $($matchingRole.displayName)" -ForegroundColor DarkGray
            continue
        }

        $assignmentBody = [ordered]@{
            principalId = $assignment.groupObjectId
            resourceId  = $spObjectId
            appRoleId   = $matchingRole.id
        } | ConvertTo-Json
        $assignmentBodyFile = Join-Path $PSScriptRoot '.app-role-assignment-body.json'
        [System.IO.File]::WriteAllText($assignmentBodyFile, $assignmentBody)
        try {
            az rest --method POST --uri "https://graph.microsoft.com/v1.0/servicePrincipals/$spObjectId/appRoleAssignedTo" --body "@$assignmentBodyFile" -o none
            if ($LASTEXITCODE -ne 0) { throw "Assigning role '$($matchingRole.displayName)' to '$label' failed." }
        }
        finally {
            Remove-Item $assignmentBodyFile -Force -ErrorAction SilentlyContinue
        }
        Write-Host "    Assigned: $label -> $($matchingRole.displayName)" -ForegroundColor DarkGray
        $assignedCount++
    }
}

$tenantId = az account show --query tenantId -o tsv

Write-Host ''
Write-Host 'Done.' -ForegroundColor Green
Write-Host ''
Write-Host 'Put these in the authentication section of whichever settings file matches your deployment mode:' -ForegroundColor Yellow
Write-Host '  - Standard: Deployment/settings/default.settings.json (authentication.tenantId / .clientId)'
Write-Host '  - Enterprise (Deployment/Deploy.ps1 -Enterprise): Deployment/settings/enterprise.settings.json (enterprise.authentication.tenantId / .clientId)'
Write-Host "  tenantId: $tenantId"
Write-Host "  clientId: $appId"
Write-Host ''
if ($assignedCount -gt 0) {
    Write-Host "Applied $assignedCount security-group role assignment(s) from $SecurityGroupsFile." -ForegroundColor Green
}
Write-Host 'Still to do (see docs/getting-started/azure-setup.md / docs/setup/enterprise/README.md):' -ForegroundColor Yellow
if ($roleAssignments.Count -eq 0) {
    Write-Host "  - Assign at least the Read role to every user/group who should operate the bot, plus whichever of the other 5 roles they need: Entra admin center -> Enterprise applications -> this app -> Users and groups. OR list Entra Security Group Object IDs in $SecurityGroupsFile and re-run this script to have it do that assignment for you. appRoleAssignmentRequired is now set, so nobody without an assignment can sign in at all."
}
else {
    Write-Host "  - Assign roles to any individual users (not groups) who should operate the bot: Entra admin center -> Enterprise applications -> this app -> Users and groups. Add more groups to $SecurityGroupsFile and re-run this script at any time. appRoleAssignmentRequired is set, so nobody without an assignment can sign in at all."
}
Write-Host '  - Grant admin consent if your tenant requires it: Entra admin center -> Enterprise applications -> this app -> Permissions -> Grant admin consent.'
