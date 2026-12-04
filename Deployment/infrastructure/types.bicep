// =============================================================================
// Shared user-defined types: the distribution-target and app-setting shapes that both
// Deployment/infrastructure/main.bicep and Deployment/infrastructure/bot/azuredeploy.bicep bind their settings/*.settings.json
// parameters to.
//
// Types only — importing this file adds no resources and no nested deployment; the compiled ARM
// JSON is identical to declaring each type inline, which is what both templates used to do.
// =============================================================================

@export()
type appSettingType = {
  name: string
  value: string
}

@export()
type dnsZoneType = {
  resourceGroup: string
  name: string
  subscriptionId: string?
}

@export()
type managedKeyVaultType = {
  resourceGroup: string
  name: string
  subscriptionId: string?
}

@export()
type appServiceSiteType = {
  resourceGroup: string
  name: string
  subscriptionId: string?
  // managedKeyVaults vaults (besides the bot's own) this site's certificates may come from.
  // App Service imports Key Vault certificates through ONE tenant-wide Microsoft service
  // principal, not a per-site identity, so Deploy.ps1 grants that principal read on the union of
  // every site's keyVaults — see docs/setup/app-services/access.md.
  keyVaults: string[]?
}

@export()
type frontDoorProfileType = {
  resourceGroup: string
  name: string
  subscriptionId: string?
  // managedKeyVaults vaults (besides the bot's own) this profile's certificates may come from.
  // Front Door reads customer certificates through ONE tenant-wide Microsoft service principal
  // (Microsoft.AzureFrontDoor-Cdn), not a per-profile identity, so Deploy.ps1 grants that principal
  // read on the union of every profile's keyVaults — see docs/setup/azure-front-doors/access.md.
  keyVaults: string[]?
}

@export()
type applicationGatewayType = {
  resourceGroup: string
  name: string
  subscriptionId: string?
  // Subnet used by this gateway's IP configuration — required for the bot's identity to be
  // granted "join" permission on it (Azure requires this on every PUT of the gateway resource,
  // regardless of certificate source — see modules/applicationgateway_rbac.bicep and
  // https://aka.ms/agsubnetjoin). Omit both to skip this grant (you'll then need to grant it
  // manually — see docs/setup/application-gateways/access.md).
  vnetName: string?
  subnetName: string?
  // Only needed when the VNet lives in a DIFFERENT resource group/subscription than the gateway
  // itself. Default to the gateway's own resourceGroup/subscriptionId when omitted.
  vnetResourceGroup: string?
  vnetSubscriptionId: string?
  // Name of the gateway's OWN pre-existing user-assigned managed identity (attaching it to the
  // gateway itself remains a manual prerequisite this deployment cannot do — see
  // docs/setup/application-gateways/requirements.md). When set, the bot's identity is
  // additionally granted "Managed Identity Operator" scoped to THIS identity resource (not the
  // gateway) — required because every distribution PUT re-affirms the gateway's linked identity,
  // even when unchanged (see modules/applicationgateway_identity_rbac.bicep). THIS identity is
  // also granted "Key Vault Secrets User" on the bot's own vault (plus the vaults in keyVaults
  // below), so the gateway can read the secrets it gets linked to (see
  // modules/target_identity_keyvault_rbac.bicep). Omit to keep granting both roles manually
  // (see docs/setup/application-gateways/access.md).
  identityName: string?
  // Only needed when the identity lives in a DIFFERENT resource group/subscription than the
  // gateway itself. Default to the gateway's own resourceGroup/subscriptionId when omitted.
  identityResourceGroup: string?
  identitySubscriptionId: string?
  // Only used with identityName. Names of managedKeyVaults vaults (settings/default.settings.json)
  // this gateway's identity may ALSO read, besides the bot's own vault, which it always gets —
  // typically a vault dedicated to this gateway. Never granted on vaults not listed here, so
  // one target can't read another target's dedicated vault.
  keyVaults: string[]?
}

@export()
type apiManagementServiceType = {
  resourceGroup: string
  name: string
  subscriptionId: string?
  // The identity the service reads Key Vault with (keyVaultReference source). Either "system" for
  // its system-assigned identity, or identityName for a user-assigned one (identityResourceGroup/
  // identitySubscriptionId default to the service's own). Set one and the deployment grants that
  // identity "Key Vault Secrets User" on the bot's own vault plus the vaults in keyVaults (see
  // modules/target_identity_keyvault_rbac.bicep); set neither to grant it manually.
  keyVaultIdentity: 'system'?
  identityName: string?
  identityResourceGroup: string?
  identitySubscriptionId: string?
  // managedKeyVaults vaults this service may ALSO read, besides the bot's own — typically one
  // dedicated to it. Never granted on vaults not listed here.
  keyVaults: string[]?
}

@export()
type containerAppType = {
  resourceGroup: string
  name: string
  subscriptionId: string?
  // The Managed Environment the custom domain certificate is uploaded to — a SIBLING resource of
  // the app, not a child of it, and not necessarily in the same resource group/subscription. Omit
  // environmentResourceGroup/environmentSubscriptionId to default to the app's own.
  environmentName: string
  environmentResourceGroup: string?
  environmentSubscriptionId: string?
  // The Managed Environment's identity it reads Key Vault with (keyVaultReference source). Either
  // "system" for the environment's system-assigned identity, or identityName for a user-assigned
  // one (identityResourceGroup/identitySubscriptionId default to the ENVIRONMENT's). Set one and the
  // deployment grants it "Key Vault Secrets User" on the bot's own vault plus the vaults in
  // keyVaults (see modules/target_identity_keyvault_rbac.bicep); set neither to grant it manually.
  keyVaultIdentity: 'system'?
  identityName: string?
  identityResourceGroup: string?
  identitySubscriptionId: string?
  // managedKeyVaults vaults the environment may ALSO read, besides the bot's own. Never granted on
  // vaults not listed here.
  keyVaults: string[]?
}

@export()
type aksClusterType = {
  resourceGroup: string
  name: string
  subscriptionId: string?
  // The user-assigned identity federated as the cluster's workload identity — what the Secrets
  // Store CSI driver reads Key Vault with (identityResourceGroup/identitySubscriptionId default to
  // the cluster's own). Set it and the deployment grants it "Key Vault Secrets User" on the bot's
  // own vault plus the vaults in keyVaults (see modules/target_identity_keyvault_rbac.bicep); omit
  // it to grant that manually.
  identityName: string?
  identityResourceGroup: string?
  identitySubscriptionId: string?
  // managedKeyVaults vaults this cluster's workload identity may ALSO read, besides the bot's own.
  // Never granted on vaults not listed here.
  keyVaults: string[]?
}

@export()
type arcMachineType = {
  resourceGroup: string
  name: string
  principalId: string
  subscriptionId: string?
  // managedKeyVaults vaults this machine's identity (principalId) may ALSO read, besides the bot's
  // own, which it always gets. Never granted on vaults not listed here.
  keyVaults: string[]?
}

@export()
type virtualMachineType = {
  resourceGroup: string
  name: string
  principalId: string
  subscriptionId: string?
  // managedKeyVaults vaults this VM's identity (principalId) may ALSO read, besides the bot's own,
  // which it always gets. Never granted on vaults not listed here.
  keyVaults: string[]?
}

