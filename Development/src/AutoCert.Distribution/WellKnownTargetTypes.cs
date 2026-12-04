namespace AutoCert.Distribution;

/// <summary>
/// Known target type identifiers used by <see cref="DistributionTarget"/>.
/// Each identifier maps 1:1 to the <see cref="ICertificateDistributor"/> that handles it.
/// Values are stable strings intended to be persisted in the registry.
/// </summary>
public static class WellKnownTargetTypes
{
    /// <summary>Log-only distributor used for wiring tests. Always reports success.</summary>
    public const string Null = "null";

    /// <summary>Azure App Service / Function App SSL binding. See <see cref="AzureAppServiceDistributor"/>.</summary>
    public const string AzureAppService = "azure.app-service";

    /// <summary>Azure Front Door (Standard/Premium) custom domain certificate. See <see cref="AzureFrontDoorDistributor"/>.</summary>
    public const string AzureFrontDoor = "azure.front-door";

    /// <summary>Azure Application Gateway SSL certificate (Key Vault-linked). See <see cref="AzureApplicationGatewayDistributor"/>.</summary>
    public const string AzureApplicationGateway = "azure.application-gateway";

    /// <summary>Azure API Management custom domain certificate (Phase 27). See <see cref="AzureApiManagementDistributor"/>.</summary>
    public const string AzureApiManagement = "azure.api-management";

    /// <summary>Azure Container Apps custom domain certificate (Phase 27). See <see cref="AzureContainerAppsDistributor"/>.</summary>
    public const string AzureContainerApps = "azure.container-apps";

    /// <summary>Azure Kubernetes Service ingress certificate, via the Secrets Store CSI Driver (Phase 27). See <see cref="AzureKubernetesDistributor"/>.</summary>
    public const string AzureAks = "azure.aks";

    /// <summary>
    /// Legacy: Azure Arc-enabled Linux server running Nginx (Phase 4). Superseded by
    /// <see cref="ArcLinux"/> + a <see cref="LinuxServices.ServicesParameter"/> parameter — never
    /// written by new registrations, kept only so pre-existing rows keep resolving (see
    /// <see cref="LinuxServices.ResolveServices"/>) without a data migration.
    /// </summary>
    public const string ArcLinuxNginx = "arc.linux.nginx";

    /// <summary>Legacy equivalent of <see cref="ArcLinuxNginx"/> for Apache2 (Phase 5). See <see cref="AzureArcLinuxDistributor"/>.</summary>
    public const string ArcLinuxApache2 = "arc.linux.apache2";

    /// <summary>
    /// Azure Arc-enabled Linux server (Phase 4/5, unified). Which web server(s) — if any — to
    /// reload after each renewal is carried in <see cref="DistributionTarget.Parameters"/> under
    /// <see cref="LinuxServices.ServicesParameter"/>, not in the target type. See
    /// <see cref="AzureArcLinuxDistributor"/>.
    /// </summary>
    public const string ArcLinux = "arc.linux";

    /// <summary>
    /// Legacy: Azure Arc-enabled Windows server running IIS (Phase 6). Superseded by
    /// <see cref="ArcWindows"/> + a <see cref="WindowsServices.ServicesParameter"/> parameter —
    /// never written by new registrations, kept only so pre-existing rows keep resolving (see
    /// <see cref="WindowsServices.ResolveServices"/>) without a data migration.
    /// </summary>
    public const string ArcWindowsIis = "arc.windows.iis";

    /// <summary>
    /// Azure Arc-enabled Windows server (unified). Which service(s) — if any — to update after each
    /// renewal is carried in <see cref="DistributionTarget.Parameters"/> under
    /// <see cref="WindowsServices.ServicesParameter"/>, not in the target type. See
    /// <see cref="AzureArcWindowsDistributor"/>.
    /// </summary>
    public const string ArcWindows = "arc.windows";

    /// <summary>
    /// Legacy: native Azure Virtual Machine (Linux) running Nginx (Phase 16). Superseded by
    /// <see cref="AzureVmLinux"/> + a <see cref="LinuxServices.ServicesParameter"/> parameter — see
    /// <see cref="ArcLinuxNginx"/>'s doc comment for the same rationale.
    /// </summary>
    public const string AzureVmLinuxNginx = "azure.vm.linux.nginx";

    /// <summary>Legacy equivalent of <see cref="AzureVmLinuxNginx"/> for Apache2 (Phase 16). See <see cref="AzureVirtualMachineLinuxDistributor"/>.</summary>
    public const string AzureVmLinuxApache2 = "azure.vm.linux.apache2";

    /// <summary>
    /// Native Azure Virtual Machine (Linux) (Phase 16, unified). See <see cref="ArcLinux"/>'s doc
    /// comment — same services-parameter model. See <see cref="AzureVirtualMachineLinuxDistributor"/>.
    /// </summary>
    public const string AzureVmLinux = "azure.vm.linux";

    /// <summary>
    /// Legacy: native Azure Virtual Machine (Windows) running IIS (Phase 16). Superseded by
    /// <see cref="AzureVmWindows"/> + a <see cref="WindowsServices.ServicesParameter"/> parameter —
    /// see <see cref="ArcWindowsIis"/>'s doc comment for the same rationale.
    /// </summary>
    public const string AzureVmWindowsIis = "azure.vm.windows.iis";

    /// <summary>
    /// Native Azure Virtual Machine (Windows) (unified). See <see cref="ArcWindows"/>'s doc
    /// comment — same services-parameter model. See <see cref="AzureVirtualMachineWindowsDistributor"/>.
    /// </summary>
    public const string AzureVmWindows = "azure.vm.windows";
}
