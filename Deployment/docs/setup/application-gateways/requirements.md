# Application Gateways — Requirements

One-time, manual prerequisites on the Application Gateway itself — things this deployment cannot
automate, because they require authority over infrastructure this deployment doesn't own (attaching
an identity, opening a listener, and so on). Complete this page **before** registering the gateway
on the web UI's Automation page.

This is the mirror image of [`access.md`](access.md): `access.md` covers what the **bot's**
identity needs (which this deployment largely automates via `Deployment/settings/*.json`); this
page covers what the **gateway itself** needs, which it never can.

These only apply to the `keyVaultReference` certificate source (the default) unless noted.

## 1. User-Assigned Managed Identity (`keyVaultReference` source only)

The Application Gateway must have a **user-assigned** managed identity attached (not the bot's
identity) — the bot cannot do this for you. Requires the **Standard_v2** or **WAF_v2** SKU — Basic
and Standard (v1) gateways don't support attaching a managed identity at all.

**The identity must be created in the same Azure region as the gateway** — attaching a
cross-region identity fails with `FailedIdentityOperation` / `does not have access to identity ...
with isolation scope 'Regional'`. Check the gateway's region first if reusing an existing identity:

```powershell
az network application-gateway show --resource-group rg-network --name my-gateway --query location -o tsv
```

Create one (skip if you already have an identity in that same region) and attach it to the gateway:

```powershell
# Create a new user-assigned identity — location MUST match the gateway's own region
az identity create --resource-group rg-network --name id-appgw-my-gateway --location <gateway-region>

# Attach it to the gateway
az network application-gateway identity assign `
  --resource-group rg-network `
  --gateway-name my-gateway `
  --identity id-appgw-my-gateway
```

Equivalently, in Azure Portal: your Application Gateway → **Identity** → under **User assigned**,
click **Add** → select an existing identity, or create one first via **Managed Identities** in the
portal search.

Verify it took:

```powershell
az network application-gateway show --resource-group rg-network --name my-gateway --query "identity.userAssignedIdentities" -o json
```

An empty/missing `identity` block here (instead of an object keyed by the identity's resource ID)
means the assignment didn't apply — re-run the `identity assign` command above.

⚠️ **Attaching this identity introduces a new, separate RBAC requirement on the bot's own
identity** — grant the bot `Managed Identity Operator` scoped to this identity resource (not the
gateway) before distributing, or every distribution attempt fails with `LinkedAuthorizationFailed`.
**This one CAN be automated**, unlike the identity-attachment step above: set `identityName` to
this identity's name on the gateway's entry in
[`appgw.settings.json`](../../../settings/templates/resources/appgw.settings.example.json) and redeploy — see
[`access.md`](access.md#auto-configure-add-to-deployment) for the exact field, or its
manual-fallback section right below that for the CLI command.

## 2. Key Vault RBAC (`keyVaultReference` source only)

That identity needs **"Key Vault Secrets User"** on the bot's Key Vault (and on any
`managedKeyVaults` vault named in that gateway's `keyVaults`), so the gateway can read the linked certificate secret. **This one CAN be
automated:** the same `identityName` from step 1 makes the deployment grant it too. Without
`identityName`, grant it manually. See [`access.md`](access.md#auto-configure-add-to-deployment)
for both options.

⚠️ If this grant is missing, the gateway rejects the **whole** update with
`ApplicationGatewayKeyVaultSecretException`, and **all** of its SSL certificates show as `Failed`,
including existing ones from other, readable vaults.

## 3. HTTPS Listener

An HTTPS listener should already exist on the gateway that references the SSL certificate name.
The distributor verifies this and logs a non-blocking warning (not a failure) if no listener's
host names match the certificate's DNS names.

If you use the **`pfx`** certificate source instead, only this step applies — steps 1 and 2 are
skipped entirely, since the gateway never talks to Key Vault itself in that mode.

Once these are in place, continue to [`access.md`](access.md) to grant the bot's own identity
access to the gateway.

## See Also

- [Setup Guide](README.md) — how Application Gateway distribution works
- [Setup Guides Index](../README.md) — all distribution targets
