# Troubleshooting Guide

Solutions for common issues and problems.

## 📋 Quick Index

- [Deployment Issues](#deployment-issues)
- [Certificate Issuance Problems](#certificate-issuance-problems)
- [Distribution Failures](#distribution-failures)
- [Web UI & Authentication](#web-ui--authentication)
- [Entra ID Credential Rotation](#entra-id-credential-rotation)
- [Performance & Scalability](#performance--scalability)
- [Getting Help](#getting-help)

---

## Deployment Issues

### Deploy.ps1 fails with "No subscriptions found"

**Error:**
```
No subscriptions found
```

**Cause:** Not logged in to Azure.

**Solution:**
```powershell
az login
az account show  # Verify correct subscription
.\Deployment\Deploy.ps1
```

---

### Deploy.ps1 fails with "Insufficient privileges"

**Error:**
```
The user does not have permission to perform action 'Microsoft.Resources/deployments/write'
```

**Cause:** Azure account doesn't have Contributor role on subscription.

**Solution:**
- Ask your Azure admin to grant you Contributor role
- Or ask them to run the deployment

Verify permissions:
```powershell
az role assignment list --assignee-object-id <your-principal-id> --query "[].roleDefinitionName"
```

---

### Bicep template validation fails

**Error:**
```
Template validation error: ...
```

**Cause:** Bicep syntax error or invalid parameter.

**Solution:**
```powershell
# Validate syntax
az bicep build --file Deployment/infrastructure/main.bicep

# Check parameters
cat Deployment/settings/main.parameters.json | ConvertFrom-Json | Format-List
```

Review error message and fix `main.bicep` or `main.parameters.json`.

---

### Deploy fails with "RoleAssignmentExists"

**Error:**
```
The role assignment already exists. The ID of the existing role assignment is <32 hex characters>. (Code: RoleAssignmentExists)
```
The failing nested deployment is named after the grant, e.g. `applicationgateway-keyvault-rbac-0`,
`appservice-rbac-1` or `dns-zone-rbac-0`. Its target shows which resource group it ran against.

**Cause:** The same role, for the same identity, on the same scope was already granted **by hand**
(Azure Portal or `az role assignment create`), and the resource has since been added to
`Deployment/settings/*.json`. The deployment names every role assignment it makes
deterministically, so it can re-run safely. A manual grant gets a random name, and Azure refuses to
create a second, identical assignment under a different name.

This typically happens when a guide's "Manual Grants" section was followed first and its
"Auto-Configure" section later, or after upgrading to a release that automates a grant that used
to be manual.

**Solution:** Delete the manual assignment and redeploy. The deployment recreates the same role
under its own name, and it stays managed by the deployment from then on. The ID in the error
message is the manual assignment's name without dashes:

```powershell
# Find it: the scope is the resource from the failing deployment, the assignee is the identity it grants
az role assignment list --scope <resource-id> --assignee <principal-object-id> `
  --query "[].{name:name, role:roleDefinitionName, createdOn:createdOn}" -o table

# Delete it (the name from the list above, which is the error's ID with dashes)
az role assignment delete --ids "<resource-id>/providers/Microsoft.Authorization/roleAssignments/<name>"
```

Redeploy straight away. Until it finishes, the identity is missing that role, and a renewal or
distribution that runs in between fails.

**Prevention:** Use either the "Auto-Configure" path or the "Manual Grants" path in each target's
`access.md` for a given resource, not both.

---

### Function App deployed but web UI shows errors

**Error:**
```
HTTP Error 502 Bad Gateway
OR
500 Internal Server Error
```

**Cause:** App not fully started, missing app settings, or build error.

**Solution:**
```powershell
# Restart Function App
az functionapp restart --resource-group <rg> --name <app-name>

# Check Function App is started
az functionapp show --resource-group <rg> --name <app-name> --query "state"

# Check app settings
az functionapp config appsettings list --resource-group <rg> --name <app-name>

# Check logs
az functionapp log tail --resource-group <rg> --name <app-name>
```

---

## Certificate Issuance Problems

### Certificate issuance fails with "Invalid DNS record"

**Error on Certificates page:**
```
Status: Failed
Message: Invalid DNS record
```

**Cause:** Bot couldn't create DNS TXT record (missing DNS provider credentials or RBAC).

**Solution:**

1. **Verify DNS provider credentials:**
   - Web UI → Setup page
   - Check DNS provider is selected
   - Credentials are filled in (not "not configured")
   - For Azure DNS: subscription is correct

2. **Verify RBAC (for Azure DNS):**
   ```powershell
   $principalId = az functionapp identity show --name <app> --resource-group <rg> --query principalId -o tsv
   az role assignment list --assignee-object-id $principalId --query "[].roleDefinitionName"
   # Should include: DNS Zone Contributor
   ```

3. **Verify DNS zone exists:**
   ```powershell
   az network dns zone list --resource-group <rg>  # Azure DNS
   # OR check in your DNS provider's dashboard (Cloudflare, etc.)
   ```

4. **Retry issuance** from Certificates page

---

### Certificate issuance fails with "Rate limited"

**Error:**
```
Status: Failed
Message: Rate limited by ACME CA
```

**Cause:** Too many requests to Let's Encrypt production in short time.

**Solution:**

1. **Use staging endpoint for testing:**
   - Web UI → Setup page
   - **ACME Endpoint:** `https://acme-staging-v02.api.letsencrypt.org/directory`
   - Save and retry
   - Staging certificates aren't trusted by browsers but have loose rate limits

2. **Production rate limits:** Let's Encrypt limits:
   - 50 certificates per domain per week
   - 5 certificates per week for exact same domain
   - Wait a week if you hit limits

3. **For permanent domains:**
   - Issue once
   - Let it renew automatically
   - Don't manually re-issue repeatedly

---

### Certificate issuance fails with "Domain validation timeout"

**Error:**
```
Status: Failed
Message: Domain validation timeout / Authorization failed
```

**Cause:** ACME CA couldn't verify DNS TXT record in time.

**Solution:**

1. **DNS propagation delay:**
   - Wait 2-5 minutes
   - Retry issuance

2. **Verify DNS record was created:**
   ```bash
   # For Azure DNS
   az network dns record-set txt list --resource-group <rg> --zone-name <zone>
   
   # For Cloudflare
   curl -s https://dns.cloudflare.com/dns-query?name=_acme-challenge.example.com&type=TXT | jq
   
   # Generic DNS lookup
   nslookup -type=TXT _acme-challenge.example.com
   ```

3. **Check ACME logs:**
   - Application Insights → Traces
   - Filter by `DnsChallengeActivities`
   - Check if record creation succeeded

---

### Certificate issuance fails with "Invalid domain"

**Error:**
```
Status: Failed
Message: Invalid domain / DNS name
```

**Cause:** Domain doesn't exist, typo, or can't be resolved.

**Solution:**

1. **Verify domain exists:**
   ```bash
   nslookup example.com
   ```

2. **Verify DNS records are public:**
   - If using Private DNS, ACME CA can't validate
   - Use public DNS zones instead

3. **Check for typos:**
   - Certificates page → Add Certificate
   - Verify DNS names are spelled correctly

---

## Distribution Failures

### Distribution shows "Failed"

**On Automation page:**
```
Target: myapp
Status: Failed
Message: Permission denied
```

**Cause:** Bot doesn't have RBAC role on target resource.

**Solution:**

1. **Identify missing role** from error message
2. **Grant role:**
   ```powershell
   # Get bot's principal ID
   $principalId = az functionapp identity show --name <app> --resource-group <rg> --query principalId -o tsv
   
   # Get target resource ID
   $resourceId = az webapp show --resource-group <rg> --name <app-service-name> --query id -o tsv
   
   # Grant Contributor role
   az role assignment create `
     --assignee-object-id $principalId `
     --role "Contributor" `
     --scope $resourceId
   ```

3. **Retry distribution** via Automation page → Redistribute

---

### Distribution shows "Resource not found"

**Error:**
```
Target: myapp
Status: Failed
Message: Resource not found
```

**Cause:** Target resource doesn't exist or name is wrong.

**Solution:**

1. **Verify resource exists:**
   ```powershell
   az webapp show --resource-group <rg> --name <app-name>
   ```

2. **Check Automation page:**
   - Verify Resource Group name
   - Verify Site/App name
   - Should match exactly (case-sensitive)

3. **Delete and re-add target** if wrong

---

### Arc machine distribution fails

**Error:**
```
Target: linux-prod-01
Status: Failed
Message: Connection timeout
```

**Cause:** Arc machine offline or unreachable.

**Solution:**

1. **Check Arc machine status:**
   ```powershell
   az connectedmachine show --resource-group <rg> --name <machine-name>
   # Should show "status": "Connected"
   ```

2. **If offline:**
   - SSH to machine
   - Check Arc agent: `systemctl status azcmagent`
   - Restart agent: `sudo systemctl restart azcmagent`

3. **Check network connectivity:**
   - Machine can reach Azure APIs
   - Check firewall/proxy settings

4. **Retry distribution** once machine is online

---

### Certificate not appearing on target after distribution

**For App Service:**

1. **Verify SSL binding exists:**
   - App Service → Custom domains (Portal)
   - Hostname should show "Secured" status
   - Certificate should match deployed cert

2. **Verify certificate thumbprint:**
   ```powershell
   # Get certificate thumbprint from Key Vault
   az keyvault certificate show --vault-name <kv> --name <cert-name> --query id
   
   # Check App Service binding
   az webapp config ssl list --resource-group <rg> --name <app-name>
   ```

3. **Restart App Service:**
   ```powershell
   az webapp restart --resource-group <rg> --name <app-name>
   ```

**For Arc Linux (Nginx/Apache2):**

1. **SSH to machine:**
   ```bash
   ssh <machine-ip>
   ```

2. **Check the Key Vault VM extension synced the certificate:**
   ```bash
   ls -la /var/lib/waagent/Microsoft.Azure.KeyVault.Store/
   # Should see <vault-name>.<cert-name>.pem and .keyid
   ```
   Nothing there, or the extension's own status stuck in `Transitioning`/`Updating`? Linux is far
   stricter about certificate trust than Windows — a certificate from a private/staging CA (root not
   in the machine's trust store) will sit forever in a retry loop here even though the identical
   certificate lands fine on a Windows target. See [distribution-engine.md's "Linux vs. Windows:
   certificate trust strictness"](../../../Development/docs/applications/distribution-engine.md#linux-vs-windows-certificate-trust-strictness)
   before assuming this is a bot/RBAC problem.

3. **Check Nginx/Apache config points at the extension's stable path:**
   ```bash
   # Nginx
   cat /etc/nginx/sites-enabled/default | grep ssl_certificate

   # Apache2
   cat /etc/apache2/sites-enabled/default.conf | grep SSLCertificate
   ```
   Should point to the paths above, not a bot-managed `/etc/nginx/certs/...` path (that layout
   belonged to the retired push-script mechanism)

4. **Reload web server:**
   ```bash
   sudo systemctl reload nginx  # Nginx
   sudo systemctl reload apache2  # Apache2
   ```
   The bot does this automatically after every renewal — a manual reload is only needed if you
   suspect that step failed (check `agents/nginx/Reload-Cert.sh`'s log for a `##ACR-RESULT##` line
   in the distribution's own error detail).

---

## Web UI & Authentication

### Web UI shows "Unauthorized"

**Error:**
```
401 Unauthorized
OR
You are not authorized to view this page
```

**Cause:** App Service Authentication not enabled or not logged in.

**Solution:**

1. **Enable authentication:**
   - Function App → Authentication (Portal)
   - Add identity provider → Microsoft
   - Configure as per [Web GUI RBAC](../getting-started/azure-setup.md#web-gui-rbac)

2. **Try private/incognito window:**
   - Clear browser cache
   - Re-login to Azure

3. **Check app role requirements:**
   - If Settings page requires role: function app must have `AutoCert.Admin` role assigned to your user

---

### Web UI shows "404 Not Found"

**Error:**
```
404 Not Found
```

**Cause:** Function App not running or web UI not deployed.

**Solution:**

1. **Verify Function App is running:**
   ```powershell
   az functionapp show --resource-group <rg> --name <app-name> --query "state"
   # Should show: Running
   ```

2. **Start if stopped:**
   ```powershell
   az functionapp start --resource-group <rg> --name <app-name>
   ```

3. **Check app was deployed:**
   ```powershell
   # Check for wwwroot files
   az functionapp deployment list --resource-group <rg> --name <app-name>
   ```

4. **Redeploy if missing:**
   ```powershell
   .\Deployment\Update.ps1
   ```

---

### Settings page changes don't apply

**Symptom:** Change DNS provider, click Save, but the certificate still fails to renew (or a
target service still misbehaves) using the old configuration.

**Cause:** Saving a Settings-page section stores the change but doesn't restart the app by
itself — nothing takes effect until the app restarts and picks it up.

**Solution:**
- Look for the "Restart service now" banner on the Settings page and click it (it appears after
  the first save; safe to click any time, including after several unrelated changes)
- After clicking it, wait 30-60 seconds, then refresh the page (F5)
- Or restart manually:
  ```powershell
  az functionapp restart --resource-group <rg> --name <app-name>
  ```

---

## Entra ID Credential Rotation

### Rotation fails with "Insufficient permissions"

**Error:**
```
Status: Failed
Message: Authorization_RequestDenied
```

**Cause:** Entra ID app registration missing `Application.ReadWrite.OwnedBy` permission or credential not owned by bot.

**Solution:**

1. **Verify Entra ID app has correct permissions:**
   - [Entra ID Portal](https://portal.azure.com/#view/Microsoft_AAD_IAM/ActiveDirectoryMenuBlade/~/RegisteredApps)
   - Select the bot's app registration
   - API Permissions
   - Should have: **Application.ReadWrite.OwnedBy** (Application permission, not Delegated)
   - If missing: **Add** → Microsoft Graph → Application permissions → Application.ReadWrite.OwnedBy

2. **Verify target app is "owned" by bot:**
   - Entra ID Applications page
   - Select target app
   - Should have checkmark in "Owned by bot" column

3. **Retry rotation**

---

### Application doesn't appear on "Entra ID Applications" page

**Cause:** App not in tenant or bot doesn't have permission to see it.

**Solution:**

1. **Verify app exists:**
   - [Entra ID Portal](https://portal.azure.com/#view/Microsoft_AAD_IAM/ActiveDirectoryMenuBlade/~/RegisteredApps)
   - Should see it in App Registrations

2. **Sync directory:**
   - Wait for the next directory sync (every 4 hours), or trigger it manually — see
     [Entra ID configuration](../setup/entra-id/configuration.md#directory-sync)

3. **Check permissions:**
   - Bot's Entra ID app should have `Directory.Read.All` or `Application.Read.All`

---

## Performance & Scalability

### Certificate issuance is slow

**Symptom:** Certificate takes 10+ minutes to issue

**Cause:** 
- ACME CA validation delay (normal, can take several minutes)
- DNS propagation delay
- Durable Functions backlog

**Solution:**
- Normal process takes 2-5 minutes
- If consistently > 10 minutes, check Application Insights logs
- Scale Function App if high load (many operations)

---

### Distribution takes too long

**Symptom:** Distribution to many targets is slow

**Cause:** Sequential distribution to each target.

**Solution:**
- Distribute to fewer targets per certificate
- Or split certificates across multiple registrations
- Distribution runs in parallel via Durable Functions orchestration

---

### High Application Insights costs

**Symptom:** Unexpected charges from Application Insights

**Cause:** Verbose logging, high volume operations.

**Solution:**
- Reduce logging level (if configurable)
- Set sampling in Application Insights
- Or use cheaper Workspace-based pricing model

---

## Getting Help

### Enable Debug Logging

Increase logging verbosity to diagnose issues:

```powershell
az functionapp config appsettings set `
  --resource-group <rg> `
  --name <app-name> `
  --settings @{
    "ApplicationInsights__LogLevel__Default" = "Debug"
  }
```

Then restart app:
```powershell
az functionapp restart --resource-group <rg> --name <app-name>
```

Logs appear in Application Insights within 1-2 minutes.

---

### Check Application Insights Logs

The queries below are plain [KQL](https://learn.microsoft.com/en-us/azure/data-explorer/kusto/query/)
— paste them directly into the Function App's **Application Insights → Logs** blade in the Azure
portal. Each also has an `az monitor app-insights query` equivalent for the CLI (needs the
`application-insights` extension: `az extension add --name application-insights`).

**Recent errors, any source:**

```kql
traces
| where severityLevel >= 2
| project timestamp, message, severityLevel, operation_Id
| order by timestamp desc
| take 100
```

**A specific function's traces** (e.g. the renewal timer):

```kql
traces
| where customDimensions.functionName == 'RenewCertificates'
| project timestamp, message, severityLevel
| order by timestamp desc
| take 50
```

**The real ACME/CA error** — use this when certificate issuance/renewal fails with the generic
"An error occurred while processing your request." (ASP.NET Core's default `ProblemDetails` title,
shown when the underlying orchestration's `FailureDetails.ErrorMessage` is empty or unhelpful).

> ⚠️ Do **not** filter on `customDimensions.CategoryName startswith 'AutoCert.Acme'` — that
> was this section's query for a while and it never actually matches anything:
> `AutoCert.Acme.AcmeClient` doesn't use `ILogger`, so no trace is ever logged under that
> category. Use the `exceptions` table's built-in `innermostType`/`innermostMessage` columns
> instead — they unwrap the exception chain automatically, no `mv-expand` needed, and work
> regardless of how many layers (Durable Task retry wrapping, the isolated-worker RPC boundary,
> etc.) sit between the ACME call and the top-level failure:

```kql
exceptions
| where innermostType == "AutoCert.Acme.AcmeProtocolException"
| project timestamp, operation_Id, error = innermostMessage
| order by timestamp desc
| take 50
```

`error` is exactly the CA's own response text plus its request id (e.g.
`Customer identifier does not exist | rqid:TCRcbmt5eA5sit_EzInZMg`) — the request id is what the
CA's own support team can look up in their server-side logs.

**Full exception chain for one specific attempt** (paste an `operation_Id` from either query
above, or from the UI/`GET /api/operations/{instanceId}`):

```kql
exceptions
| where operation_Id == "<paste operation_Id here>"
| project timestamp, type, outerMessage, innermostType, innermostMessage
| order by timestamp desc
```

CLI equivalent for the ACME/CA query:

```powershell
az monitor app-insights query --app <app-id> --resource-group <rg> --analytics-query "
exceptions
| where innermostType == 'AutoCert.Acme.AcmeProtocolException'
| project timestamp, operation_Id, error = innermostMessage
| order by timestamp desc
| take 50
"
```

---

### Collect Diagnostic Information

When asking for help, collect:

1. **Error message and timestamp**
2. **Function App name and resource group**
3. **Operation ID** (from error or UI)
4. **Application Insights logs** (last 100 traces with errors)
5. **What you were trying to do**

```powershell
# Export logs to file
az monitor app-insights query --app <app-id> --analytics-query "traces" > logs.json
```

---

### Contact Support

- **Issue tracker:** Report bugs in project issue tracker
- **Documentation:** Check [INDEX.md](../INDEX.md) for complete docs
- **Logs:** Check Application Insights for detailed error info

---

## See Also

- [FAQ](faq.md) — Common questions
- [Getting Started](../getting-started/README.md) — Setup help
- [Setup Guides](../setup/README.md) — Permission issues, per distribution target
