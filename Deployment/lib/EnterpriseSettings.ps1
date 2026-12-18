<#
.SYNOPSIS
  Enterprise-mode (Phase 20) settings validation for Deployment/Deploy.ps1.

.DESCRIPTION
  Dot-sourced by Deploy.ps1. Validation is deliberately split in two: everything that can be
  checked from the settings file alone runs BEFORE any Azure call and reports every problem at
  once (nothing is more tedious than fixing one missing field per deploy attempt), and the
  read-only `az` lookups run afterwards, once the subscription context is set. Both run long
  before the deployment itself, because an Enterprise deployment that fails halfway leaves a
  half-networked Function App behind.
#>

function Test-IsGuid {
    param([string]$Value)

    $parsed = [Guid]::Empty
    return [Guid]::TryParse($Value, [ref]$parsed)
}

function Get-EnterpriseSettings {
    param([string]$Path)

    if (-not (Test-Path $Path)) {
        throw "Enterprise settings file '$Path' not found. -Enterprise requires it; the repository ships a template at Deployment/settings/enterprise.settings.json."
    }

    $document = Get-Content $Path -Raw | ConvertFrom-Json

    if (-not $document.PSObject.Properties.Match('enterprise')) {
        throw "Enterprise settings file '$Path' has no 'enterprise' object. Compare it against the template in the repository."
    }

    return $document.enterprise
}

function Assert-EnterpriseSettings {
    param(
        $Settings,
        [string]$Path,
        [switch]$PurgeProtectionAccepted
    )

    $problems = New-Object System.Collections.Generic.List[string]
    $warnings = New-Object System.Collections.Generic.List[string]

    # -- Network: bring-your-own VNet and subnets -----------------------------
    if (-not $Settings.network.vnet.resourceGroup) { $problems.Add("network.vnet.resourceGroup is required — the resource group holding the existing virtual network.") }
    if (-not $Settings.network.vnet.name) { $problems.Add("network.vnet.name is required — the name of the existing virtual network.") }
    if (-not $Settings.network.integrationSubnetName) { $problems.Add("network.integrationSubnetName is required — an empty subnet delegated to 'Microsoft.App/environments', used for the Function App's outbound VNet integration.") }
    if (-not $Settings.network.privateEndpointSubnetName) { $problems.Add("network.privateEndpointSubnetName is required — the subnet holding the bot's inbound private endpoints.") }

    if ($Settings.network.integrationSubnetName -and $Settings.network.integrationSubnetName -eq $Settings.network.privateEndpointSubnetName) {
        $problems.Add("network.integrationSubnetName and network.privateEndpointSubnetName must be different subnets — the integration subnet is delegated and cannot host private endpoints.")
    }

    $peSubnetPrefix = $Settings.network.privateEndpointSubnetAddressPrefix
    if ($peSubnetPrefix -and $peSubnetPrefix -notmatch '^(25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(\.(25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)){3}/(1[6-9]|2[0-8])$') {
        $problems.Add("network.privateEndpointSubnetAddressPrefix '$peSubnetPrefix' is not an IPv4 range from /16 to /28 (for example 10.0.1.0/27). Leave it empty when the private endpoint subnet already exists.")
    }

    foreach ($field in 'privateEndpointSubnetNsgName', 'privateEndpointSubnetRouteTableName') {
        $value = $Settings.network.$field
        if ($value -and $value -notmatch '^[a-zA-Z0-9]([a-zA-Z0-9_.-]{0,78}[a-zA-Z0-9_])?$') {
            $problems.Add("network.$field '$value' is not a valid name: 1-80 letters, digits, '_', '.' or '-', starting with a letter or digit and ending with a letter, digit or '_'. Leave it empty for AutoCert's standard name.")
        }
    }

    if (-not $Settings.network.routeAllTrafficThroughVnet) {
        $warnings.Add("network.routeAllTrafficThroughVnet is false: outbound traffic will bypass the integration subnet's route table, so your hub firewall will not see the bot's egress.")
    }

    # -- Private DNS zones ----------------------------------------------------
    $dnsMode = $Settings.privateDnsZones.mode
    if ($dnsMode -notin @('existing', 'policy')) {
        $problems.Add("privateDnsZones.mode must be 'existing' (this deployment attaches the private DNS zone groups) or 'policy' (an Azure Policy DeployIfNotExists assignment owns DNS registration instead). Found '$dnsMode'.")
    }
    elseif ($dnsMode -eq 'existing') {
        if (-not $Settings.privateDnsZones.resourceGroup) { $problems.Add("privateDnsZones.resourceGroup is required when privateDnsZones.mode is 'existing' — the resource group holding the centrally-managed private DNS zones.") }

        foreach ($zoneField in @('sites', 'vault', 'blob', 'queue', 'table')) {
            if (-not $Settings.privateDnsZones.$zoneField) {
                $problems.Add("privateDnsZones.$zoneField is required when privateDnsZones.mode is 'existing'.")
            }
        }
    }

    # -- Monitoring -----------------------------------------------------------
    # logAnalyticsWorkspaceResourceId is OPTIONAL: empty means this deployment creates its own new
    # workspace (monitoring.resourceGroup/subscriptionId/createResourceGroup below control where),
    # same createNew/placement mechanism Deployment/infrastructure/main.bicep already offers standard deployments —
    # just sourced from this file's own fields instead of default.settings.json's placement block.
    $workspaceId = $Settings.monitoring.logAnalyticsWorkspaceResourceId
    if ($workspaceId -and $workspaceId -notmatch '^/subscriptions/[^/]+/resourceGroups/[^/]+/providers/Microsoft\.OperationalInsights/workspaces/[^/]+$') {
        $problems.Add("monitoring.logAnalyticsWorkspaceResourceId does not look like a Log Analytics workspace resource ID: '$workspaceId'. Expected /subscriptions/<id>/resourceGroups/<rg>/providers/Microsoft.OperationalInsights/workspaces/<name>. Leave it empty instead to have this deployment create its own workspace.")
    }

    if (-not $workspaceId) {
        $monitoringSubId = $Settings.monitoring.subscriptionId
        if ($monitoringSubId -and -not (Test-IsGuid $monitoringSubId)) {
            $problems.Add("monitoring.subscriptionId is not a GUID: '$monitoringSubId'.")
        }
        if ($monitoringSubId -and -not $Settings.monitoring.resourceGroup) {
            $problems.Add("monitoring.subscriptionId is set but monitoring.resourceGroup is empty — a subscription alone doesn't say which resource group the new workspace should land in.")
        }
    }

    if ($Settings.monitoring.diagnosticsRetentionDays -lt 1) {
        $problems.Add("monitoring.diagnosticsRetentionDays must be at least 1.")
    }

    if ((-not $Settings.monitoring.actionGroupResourceId) -and (-not $Settings.monitoring.alertEmails -or $Settings.monitoring.alertEmails.Count -eq 0)) {
        $warnings.Add("Neither monitoring.actionGroupResourceId nor monitoring.alertEmails is set: alert rules will be deployed with no receiver. Fine if the Phase 19 notification channels already cover you, otherwise set one of them.")
    }

    # -- Identity (optional) --------------------------------------------------
    $identityId = $Settings.identity.userAssignedIdentityResourceId
    if ($identityId -and $identityId -notmatch '^/subscriptions/[^/]+/resourceGroups/[^/]+/providers/Microsoft\.ManagedIdentity/userAssignedIdentities/[^/]+$') {
        $problems.Add("identity.userAssignedIdentityResourceId does not look like a user-assigned managed identity resource ID: '$identityId'. Leave it empty to have this deployment create the identity itself.")
    }

    # -- Authentication -------------------------------------------------------
    if (-not $Settings.authentication.tenantId) {
        $problems.Add("authentication.tenantId is required — the Directory (tenant) ID of the Entra ID app registration fronting the web UI. Run Deployment/Pre-install.ps1 to create one.")
    }
    elseif (-not (Test-IsGuid $Settings.authentication.tenantId)) {
        $problems.Add("authentication.tenantId is not a GUID: '$($Settings.authentication.tenantId)'.")
    }

    if (-not $Settings.authentication.clientId) {
        $problems.Add("authentication.clientId is required — the Application (client) ID of the Entra ID app registration fronting the web UI. This is NOT one of default.settings.json's entraReaderApp/entraSubTenant apps, which govern Microsoft Graph access rather than who may operate the bot (though this script does add the bot as an Owner of it too — see Deployment/settings/resources/entraid.settings.json).")
    }
    elseif (-not (Test-IsGuid $Settings.authentication.clientId)) {
        $problems.Add("authentication.clientId is not a GUID: '$($Settings.authentication.clientId)'.")
    }

    if (-not $Settings.authentication.requireAppRoles) {
        $warnings.Add("authentication.requireAppRoles is false: every authenticated user in the tenant will be able to issue, revoke and redistribute certificates and rotate Entra credentials. That is authentication without authorization — leave it true unless you have a specific reason.")
    }

    # -- Data protection ------------------------------------------------------
    if ($Settings.dataProtection.storageSku -notin @('Standard_LRS', 'Standard_ZRS', 'Standard_GRS', 'Standard_GZRS')) {
        $problems.Add("dataProtection.storageSku must be one of Standard_LRS, Standard_ZRS, Standard_GRS, Standard_GZRS. Found '$($Settings.dataProtection.storageSku)'.")
    }

    if ($Settings.dataProtection.keyVaultSku -notin @('standard', 'premium')) {
        $problems.Add("dataProtection.keyVaultSku must be 'standard' or 'premium'. Found '$($Settings.dataProtection.keyVaultSku)'.")
    }

    if ($Settings.dataProtection.softDeleteRetentionInDays -lt 7 -or $Settings.dataProtection.softDeleteRetentionInDays -gt 90) {
        $problems.Add("dataProtection.softDeleteRetentionInDays must be between 7 and 90 (Azure Key Vault's allowed range). Found '$($Settings.dataProtection.softDeleteRetentionInDays)'.")
    }

    if ($Settings.dataProtection.enablePurgeProtection -and -not $PurgeProtectionAccepted) {
        $problems.Add("dataProtection.enablePurgeProtection is true, which is IRREVERSIBLE: the Key Vault and its deleted secrets cannot be permanently removed until the $($Settings.dataProtection.softDeleteRetentionInDays)-day soft-delete window expires, so the vault name cannot be reused within it. Re-run with -AcceptPurgeProtection to confirm, or set the field to false.")
    }

    foreach ($warning in $warnings) {
        Write-Warning $warning
    }

    if ($problems.Count -gt 0) {
        $detail = ($problems | ForEach-Object { "  - $_" }) -join [Environment]::NewLine
        throw @"
Enterprise mode requires $($problems.Count) setting(s) to be fixed in '$Path' before deploying:

$detail

Nothing has been deployed. See docs/enterprise/README.md for what each field means.
"@
    }
}

function Assert-EnterprisePreflight {
    param(
        $Settings,
        [string]$BotResourceGroup
    )

    Write-Host '==> Enterprise pre-flight checks' -ForegroundColor Cyan

    # Storage redundancy cannot be changed in place between locally- and zone-redundant: Azure
    # rejects the whole deployment at preflight with nothing more useful than "Values for request
    # parameters are invalid: sku". Catch it here while we can still explain it. Only meaningful
    # for an existing deployment, so it is skipped entirely when default.settings.json's bot
    # section is still empty (greenfield, before the first deploy).
    if ($BotResourceGroup) {
        $accountsJson = az storage account list --resource-group $BotResourceGroup --query '[].{name:name, sku:sku.name}' -o json 2>$null

        if ($LASTEXITCODE -eq 0 -and $accountsJson) {
            $accounts = @($accountsJson | ConvertFrom-Json)

            # Only decisive when there is exactly one — a resource group with several storage
            # accounts gives us no way to tell which one is the bot's.
            if ($accounts.Count -eq 1 -and $accounts[0].sku -ne $Settings.dataProtection.storageSku) {
                throw "Storage account '$($accounts[0].name)' in resource group '$BotResourceGroup' is '$($accounts[0].sku)', but dataProtection.storageSku asks for '$($Settings.dataProtection.storageSku)'. Azure does not allow changing storage redundancy in place between locally- and zone-redundant, so this deployment would fail preflight. Either set dataProtection.storageSku to '$($accounts[0].sku)' to keep the account as it is, or migrate the account first (az storage account update --sku, only for the conversions Azure supports, or a customer-initiated migration) and then deploy. Zone redundancy is only free of charge on a NEW deployment."
            }

            if ($accounts.Count -eq 1) {
                Write-Host "    Storage account '$($accounts[0].name)' already matches dataProtection.storageSku ($($accounts[0].sku))." -ForegroundColor DarkGray
            }
        }

        # Key Vault SKU (standard/premium) has the same immutability problem as storage redundancy
        # above: Azure does not support changing an existing vault's SKU in place. Only relevant
        # when this deployment owns vault creation (default.settings.json's keyVault.name/
        # resourceGroup empty) — a bring-your-own vault's SKU is never touched by this deployment
        # regardless of dataProtection.keyVaultSku, so there is nothing to check for that case.
        $vaultsJson = az keyvault list --resource-group $BotResourceGroup --query '[].{name:name, sku:properties.sku.name}' -o json 2>$null

        if ($LASTEXITCODE -eq 0 -and $vaultsJson) {
            $vaults = @($vaultsJson | ConvertFrom-Json)

            if ($vaults.Count -eq 1 -and $vaults[0].sku -ne $Settings.dataProtection.keyVaultSku) {
                throw "Key Vault '$($vaults[0].name)' in resource group '$BotResourceGroup' is '$($vaults[0].sku)', but dataProtection.keyVaultSku asks for '$($Settings.dataProtection.keyVaultSku)'. Azure does not allow changing a Key Vault's SKU in place. Set dataProtection.keyVaultSku to '$($vaults[0].sku)' to keep the vault as it is, or delete and recreate the vault under a new SKU (a real migration — certificates, secrets and access policies do not carry over automatically) if you specifically need the other SKU. This check only applies to a vault this deployment created; a bring-your-own vault (default.settings.json's keyVault.name/resourceGroup set) is never modified regardless of this setting."
            }

            if ($vaults.Count -eq 1) {
                Write-Host "    Key Vault '$($vaults[0].name)' already matches dataProtection.keyVaultSku ($($vaults[0].sku))." -ForegroundColor DarkGray
            }
        }
    }

    $vnetSubscriptionArgs = @()
    if ($Settings.network.vnet.subscriptionId) { $vnetSubscriptionArgs = @('--subscription', $Settings.network.vnet.subscriptionId) }

    # Integration subnet: must exist AND be delegated to Microsoft.App/environments. Without the
    # delegation the Function App's VNet integration fails with an error that does not name the
    # delegation, so it is worth an explicit check here.
    $integrationSubnetJson = az network vnet subnet show `
        --resource-group $Settings.network.vnet.resourceGroup `
        --vnet-name $Settings.network.vnet.name `
        --name $Settings.network.integrationSubnetName `
        -o json @vnetSubscriptionArgs 2>$null

    if ($LASTEXITCODE -ne 0 -or -not $integrationSubnetJson) {
        throw "Integration subnet '$($Settings.network.integrationSubnetName)' not found in VNet '$($Settings.network.vnet.name)' (resource group '$($Settings.network.vnet.resourceGroup)'). Enterprise mode never creates subnets — ask whoever owns the virtual network to create it, delegated to 'Microsoft.App/environments'."
    }

    $integrationSubnet = $integrationSubnetJson | ConvertFrom-Json
    $delegations = @($integrationSubnet.delegations | ForEach-Object { $_.serviceName })

    if ($delegations -notcontains 'Microsoft.App/environments') {
        $found = if ($delegations.Count -gt 0) { $delegations -join ', ' } else { '(none)' }
        throw "Integration subnet '$($Settings.network.integrationSubnetName)' is not delegated to 'Microsoft.App/environments' (found: $found). Flex Consumption VNet integration requires that delegation. Fix: az network vnet subnet update --resource-group $($Settings.network.vnet.resourceGroup) --vnet-name $($Settings.network.vnet.name) --name $($Settings.network.integrationSubnetName) --delegations Microsoft.App/environments"
    }

    Write-Host "    Integration subnet '$($Settings.network.integrationSubnetName)' is delegated to Microsoft.App/environments." -ForegroundColor DarkGray

    # Private endpoint subnet: must exist, unless network.privateEndpointSubnetAddressPrefix asks
    # this deployment to create it. A non-Disabled privateEndpointNetworkPolicies is only a
    # warning — Azure now allows private endpoints alongside NSG/UDR policies, but it is worth
    # surfacing since it changes how traffic to the endpoint is filtered.
    $peSubnetJson = az network vnet subnet show `
        --resource-group $Settings.network.vnet.resourceGroup `
        --vnet-name $Settings.network.vnet.name `
        --name $Settings.network.privateEndpointSubnetName `
        -o json @vnetSubscriptionArgs 2>$null

    $peSubnetFound = ($LASTEXITCODE -eq 0 -and $peSubnetJson)
    $peSubnetPrefix = $Settings.network.privateEndpointSubnetAddressPrefix

    if (-not $peSubnetFound) {
        if (-not $peSubnetPrefix) {
            throw "Private endpoint subnet '$($Settings.network.privateEndpointSubnetName)' not found in VNet '$($Settings.network.vnet.name)' (resource group '$($Settings.network.vnet.resourceGroup)'). Create it, or set network.privateEndpointSubnetAddressPrefix (for example 10.0.1.0/27) to have this deployment create it."
        }

        Write-Host "    Private endpoint subnet '$($Settings.network.privateEndpointSubnetName)' does not exist; it will be created with address range $peSubnetPrefix (needs Network Contributor on the VNet)." -ForegroundColor DarkGray

        # The NSG and route table attached to the new subnet, in the VNet's resource group. A name
        # given here that already exists is attached as it is: the template must not PUT it, which
        # would replace its rules/routes. An empty name means AutoCert's standard name, which the
        # template derives and creates together with the subnet (it only ever exists already after
        # an earlier attempt of this same deployment failed half-way).
        $nsgExists = $false
        $nsgName = $Settings.network.privateEndpointSubnetNsgName
        if ($nsgName) {
            $null = az network nsg show --resource-group $Settings.network.vnet.resourceGroup --name $nsgName --query id -o tsv @vnetSubscriptionArgs 2>$null
            $nsgExists = ($LASTEXITCODE -eq 0)
            $nsgAction = if ($nsgExists) { 'exists; attached as it is' } else { 'will be created' }
            Write-Host "    Network security group '$nsgName' $nsgAction." -ForegroundColor DarkGray
        }
        else {
            Write-Host "    Network security group: AutoCert's standard name, created in '$($Settings.network.vnet.resourceGroup)'." -ForegroundColor DarkGray
        }

        $routeTableExists = $false
        $routeTableName = $Settings.network.privateEndpointSubnetRouteTableName
        if ($routeTableName) {
            $null = az network route-table show --resource-group $Settings.network.vnet.resourceGroup --name $routeTableName --query id -o tsv @vnetSubscriptionArgs 2>$null
            $routeTableExists = ($LASTEXITCODE -eq 0)
            $routeTableAction = if ($routeTableExists) { 'exists; attached as it is' } else { 'will be created' }
            Write-Host "    Route table '$routeTableName' $routeTableAction." -ForegroundColor DarkGray
        }
        else {
            Write-Host "    Route table: AutoCert's standard name, created in '$($Settings.network.vnet.resourceGroup)'." -ForegroundColor DarkGray
        }

        $Settings.network | Add-Member -MemberType NoteProperty -Name 'privateEndpointSubnetStatus' -Force -Value ([pscustomobject]@{
            nsgExists        = $nsgExists
            routeTableExists = $routeTableExists
        })
    }
    else {
        $peSubnet = $peSubnetJson | ConvertFrom-Json
        if ($peSubnet.privateEndpointNetworkPolicies -and $peSubnet.privateEndpointNetworkPolicies -ne 'Disabled') {
            Write-Warning "Private endpoint subnet '$($Settings.network.privateEndpointSubnetName)' has privateEndpointNetworkPolicies = '$($peSubnet.privateEndpointNetworkPolicies)'. Network policies will apply to the bot's private endpoints; make sure the subnet's NSG and route table allow the traffic."
        }

        # Already there: clear the prefix so the template never PUTs over an existing subnet (that
        # would replace its properties and drop an NSG or route table the platform team attached).
        if ($peSubnetPrefix) {
            Write-Host "    Private endpoint subnet '$($Settings.network.privateEndpointSubnetName)' already exists; network.privateEndpointSubnetAddressPrefix is ignored." -ForegroundColor DarkGray
        }
        else {
            Write-Host "    Private endpoint subnet '$($Settings.network.privateEndpointSubnetName)' exists." -ForegroundColor DarkGray
        }
    }

    if ($peSubnetFound -or -not $peSubnetPrefix) {
        $Settings.network | Add-Member -MemberType NoteProperty -Name 'privateEndpointSubnetAddressPrefix' -Value '' -Force
    }

    # Private DNS zones, when this deployment (rather than an Azure Policy) owns the zone groups.
    # 'existing' no longer means "must already exist": for each of the five zones this records
    # whether it (and its link to network.vnet) is already there, or needs creating — attached
    # onto $Settings.privateDnsZones as 'zoneStatus' so Invoke-InfrastructureDeployment can tell
    # Deployment/infrastructure/bot/azuredeploy.bicep's private_dns_zone.bicep module which zones/links to create
    # alongside referencing whichever already exist, untouched.
    if ($Settings.privateDnsZones.mode -eq 'existing') {
        $dnsSubscriptionArgs = @()
        if ($Settings.privateDnsZones.subscriptionId) { $dnsSubscriptionArgs = @('--subscription', $Settings.privateDnsZones.subscriptionId) }

        $vnetSubId = $Settings.network.vnet.subscriptionId
        if (-not $vnetSubId) { $vnetSubId = az account show --query id -o tsv }
        $vnetResourceId = "/subscriptions/$vnetSubId/resourceGroups/$($Settings.network.vnet.resourceGroup)/providers/Microsoft.Network/virtualNetworks/$($Settings.network.vnet.name)"

        $zoneStatus = [ordered]@{}
        $toCreate = New-Object System.Collections.Generic.List[string]
        $toLink = New-Object System.Collections.Generic.List[string]

        foreach ($zoneField in @('sites', 'vault', 'blob', 'queue', 'table')) {
            $zoneName = $Settings.privateDnsZones.$zoneField

            az network private-dns zone show `
                --resource-group $Settings.privateDnsZones.resourceGroup `
                --name $zoneName `
                -o none @dnsSubscriptionArgs 2>$null
            $zoneExists = ($LASTEXITCODE -eq 0)

            $vnetLinked = $false
            if ($zoneExists) {
                $linksJson = az network private-dns link vnet list `
                    --resource-group $Settings.privateDnsZones.resourceGroup `
                    --zone-name $zoneName `
                    -o json @dnsSubscriptionArgs 2>$null
                if ($LASTEXITCODE -eq 0 -and $linksJson) {
                    $links = @($linksJson | ConvertFrom-Json)
                    $vnetLinked = [bool]($links | Where-Object { $_.virtualNetwork.id -ieq $vnetResourceId })
                }
            }

            $zoneStatus[$zoneField] = [pscustomobject]@{ exists = $zoneExists; vnetLinked = $vnetLinked }
            if (-not $zoneExists) { $toCreate.Add($zoneName) }
            if (-not $vnetLinked) { $toLink.Add($zoneName) }
        }

        $Settings.privateDnsZones | Add-Member -MemberType NoteProperty -Name 'zoneStatus' -Value ([pscustomobject]$zoneStatus) -Force

        if ($toCreate.Count -gt 0) {
            Write-Host "    Private DNS zone(s) to be created in '$($Settings.privateDnsZones.resourceGroup)': $($toCreate -join ', ')." -ForegroundColor Yellow
        }
        if ($toLink.Count -gt 0) {
            Write-Host "    Private DNS zone(s) to be linked to VNet '$($Settings.network.vnet.name)': $($toLink -join ', ')." -ForegroundColor Yellow
        }
        if ($toCreate.Count -eq 0 -and $toLink.Count -eq 0) {
            Write-Host "    All 5 private DNS zones already exist and are linked to the VNet, in '$($Settings.privateDnsZones.resourceGroup)'." -ForegroundColor DarkGray
        }
    }
    else {
        Write-Host "    privateDnsZones.mode is 'policy' — skipping zone checks; Azure Policy owns DNS registration." -ForegroundColor DarkGray
    }

    # Log Analytics workspace: only checked when referencing an EXISTING one. An empty
    # logAnalyticsWorkspaceResourceId means this deployment creates its own new workspace instead
    # (monitoring.resourceGroup/subscriptionId/createResourceGroup below decide where) — which does
    # not exist yet, so there is nothing to check.
    if ($Settings.monitoring.logAnalyticsWorkspaceResourceId) {
        az resource show --ids $Settings.monitoring.logAnalyticsWorkspaceResourceId -o none 2>$null
        if ($LASTEXITCODE -ne 0) {
            throw "Log Analytics workspace '$($Settings.monitoring.logAnalyticsWorkspaceResourceId)' not found, or the signed-in identity cannot read it."
        }

        Write-Host '    Log Analytics workspace found.' -ForegroundColor DarkGray
    }
    else {
        Write-Host '    monitoring.logAnalyticsWorkspaceResourceId is empty — this deployment will create a new workspace.' -ForegroundColor DarkGray
    }

    if ($Settings.identity.userAssignedIdentityResourceId) {
        az resource show --ids $Settings.identity.userAssignedIdentityResourceId -o none 2>$null
        if ($LASTEXITCODE -ne 0) {
            throw "User-assigned managed identity '$($Settings.identity.userAssignedIdentityResourceId)' not found, or the signed-in identity cannot read it. Leave identity.userAssignedIdentityResourceId empty to have this deployment create one."
        }

        Write-Host '    User-assigned managed identity found.' -ForegroundColor DarkGray
    }

    if ($Settings.monitoring.actionGroupResourceId) {
        az resource show --ids $Settings.monitoring.actionGroupResourceId -o none 2>$null
        if ($LASTEXITCODE -ne 0) {
            throw "Action group '$($Settings.monitoring.actionGroupResourceId)' not found, or the signed-in identity cannot read it."
        }

        Write-Host '    Action group found.' -ForegroundColor DarkGray
    }
}
