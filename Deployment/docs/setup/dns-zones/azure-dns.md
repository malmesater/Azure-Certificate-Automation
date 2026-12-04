# Azure DNS / Azure Private DNS — Setup

## What This Does

The bot uses DNS records to prove domain ownership during certificate renewal (ACME DNS-01
challenges). It also manages CNAME records for automatic custom-domain binding on App Service and
Front Door targets.

## Required Role and Scope

| Role | Scope | Why |
| --- | --- | --- |
| **DNS Zone Contributor** | Each zone individually | Create/delete TXT records for ACME challenges and CNAME records for domain verification |

Azure Private DNS zones use the same role and configuration — the only practical difference is
that ACME certificate authorities can't validate private DNS records (they're not on the public
internet), so private zones only work for internal testing or a special ACME setup.

## Auto-Configure: Add to Deployment

Add your DNS zones to
[`Deployment/settings/default.settings.json`](../../../settings/templates/default.settings.example.json):

```json
"dnsZones": [
  { "resourceGroup": "rg-dns", "name": "example.com" },
  { "resourceGroup": "rg-dns", "name": "another-example.com" }
]
```

Then redeploy. The Bicep deployment automatically grants the bot `DNS Zone Contributor` on each
zone.

**Add `"subscriptionId"` only if** the zone lives in a different subscription than the rest of the
deployment:

```json
"dnsZones": [
  { "resourceGroup": "rg-dns", "name": "example.com", "subscriptionId": "<different-sub-id>" }
]
```

> ⚠️ **Choose one path per resource: Auto-Configure or the manual grant below, not both.** A role
> granted here by hand makes a later deployment fail with `RoleAssignmentExists` once the same
> resource is added to the settings file. To switch to Auto-Configure, delete the manual
> assignment and then redeploy. See
> [Deploy fails with "RoleAssignmentExists"](../../troubleshooting/README.md#deploy-fails-with-roleassignmentexists).

## Manual Grant (CLI)

```powershell
$botPrincipalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

az role assignment create `
  --assignee-object-id $botPrincipalId `
  --assignee-principal-type ServicePrincipal `
  --role "DNS Zone Contributor" `
  --scope /subscriptions/<sub>/resourceGroups/rg-dns/providers/Microsoft.Network/dnsZones/example.com
```

## Important: Zone Ambiguity Gotcha

By default, the bot resolves zones by **listing every zone** in the configured Subscription ID and
matching by domain suffix. If that subscription contains multiple zones with overlapping names
(e.g. both `example.com` and `sub.example.com`), or if the zone you granted access to lives in a
**different subscription**, the bot may silently pick the wrong zone or find none — even though
the role assignment is correct.

**Fix:** set the optional **"DNS zone(s)"** field on the Settings page to pin the provider to
specific zones:

- Format: `resourceGroup/zoneName`
- Example: `rg-dns/example.com`
- Multiple zones: comma-separated

This also only needs per-zone **read** access rather than subscription-wide **list** access,
matching least-privilege principles.

## Credentials in Web UI

1. Go to Web UI → **Setup** page → **DNS Providers** category → Add provider
2. Select **Azure DNS** or **Azure Private DNS**
3. **Subscription:** select or enter your subscription ID (the default used by zones that don't
   specify their own)
4. **DNS Zones:** (optional) pin specific zones — see the gotcha above
5. Save

## Verify Your Setup

```powershell
$botPrincipalId = az functionapp identity show --name <function-app-name> --resource-group <rg> --query principalId -o tsv

az role assignment list `
  --scope /subscriptions/<sub>/resourceGroups/rg-dns/providers/Microsoft.Network/dnsZones/example.com `
  --query "[?principalId=='$botPrincipalId']"
```

You should see a `DNS Zone Contributor` assignment.

## See Also

- [`dns-providers.md`](dns-providers.md) — non-Azure DNS providers
- [`troubleshooting.md`](troubleshooting.md) — common issues
