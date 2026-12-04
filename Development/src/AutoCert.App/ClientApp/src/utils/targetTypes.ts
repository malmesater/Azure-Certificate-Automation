/**
 * Shared target-type constants, labels, and cascading-dropdown helpers for distribution targets.
 *
 * Target-type string constants below must stay in sync with
 * `src/AutoCert.Distribution/WellKnownTargetTypes.cs`.
 */

export const TARGET_TYPE_APP_SERVICE = 'azure.app-service';
export const TARGET_TYPE_FRONT_DOOR = 'azure.front-door';
export const TARGET_TYPE_APP_GATEWAY = 'azure.application-gateway';
export const TARGET_TYPE_API_MANAGEMENT = 'azure.api-management';
export const TARGET_TYPE_CONTAINER_APPS = 'azure.container-apps';
export const TARGET_TYPE_AKS = 'azure.aks';

/**
 * Legacy per-webserver Linux target types — superseded by TARGET_TYPE_ARC_LINUX /
 * TARGET_TYPE_AZURE_VM_LINUX below plus a "services" parameter (see LINUX_SERVICE_OPTIONS). Never
 * produced by new registrations from this UI; kept only so existing rows still decompose/label
 * correctly (decomposeVmServices, TARGET_TYPE_LABELS) without a data migration — mirrors
 * WellKnownTargetTypes.cs's own ArcLinuxNginx/ArcLinuxApache2/AzureVmLinuxNginx/AzureVmLinuxApache2.
 */
export const TARGET_TYPE_ARC_LINUX_NGINX = 'arc.linux.nginx';
export const TARGET_TYPE_ARC_LINUX_APACHE2 = 'arc.linux.apache2';
export const TARGET_TYPE_AZURE_VM_LINUX_NGINX = 'azure.vm.linux.nginx';
export const TARGET_TYPE_AZURE_VM_LINUX_APACHE2 = 'azure.vm.linux.apache2';

/** Unified Linux target types — which service(s), if any, to reload lives in Parameters.services, not the type string. */
export const TARGET_TYPE_ARC_LINUX = 'arc.linux';
export const TARGET_TYPE_AZURE_VM_LINUX = 'azure.vm.linux';

/**
 * Legacy per-webserver Windows target types — superseded by TARGET_TYPE_ARC_WINDOWS /
 * TARGET_TYPE_AZURE_VM_WINDOWS plus a "services" parameter, exactly like the Linux pair above.
 */
export const TARGET_TYPE_ARC_WINDOWS_IIS = 'arc.windows.iis';
export const TARGET_TYPE_AZURE_VM_WINDOWS_IIS = 'azure.vm.windows.iis';

/** Unified Windows target types — which service(s), if any, to update lives in Parameters.services. */
export const TARGET_TYPE_ARC_WINDOWS = 'arc.windows';
export const TARGET_TYPE_AZURE_VM_WINDOWS = 'azure.vm.windows';

/** Every target-type string that represents a virtual machine (Azure or Azure Arc), current and legacy. */
export const VM_TARGET_TYPES = [
  TARGET_TYPE_ARC_LINUX,
  TARGET_TYPE_ARC_LINUX_NGINX,
  TARGET_TYPE_ARC_LINUX_APACHE2,
  TARGET_TYPE_ARC_WINDOWS,
  TARGET_TYPE_ARC_WINDOWS_IIS,
  TARGET_TYPE_AZURE_VM_LINUX,
  TARGET_TYPE_AZURE_VM_LINUX_NGINX,
  TARGET_TYPE_AZURE_VM_LINUX_APACHE2,
  TARGET_TYPE_AZURE_VM_WINDOWS,
  TARGET_TYPE_AZURE_VM_WINDOWS_IIS,
] as const;

export type VmPlatform = 'azure' | 'arc';
export type VmOs = 'windows' | 'linux';

/** A Linux service the bot can reload after a certificate renewal — see LinuxServices.KnownServices in the backend. Extend both lists together to add a new one. */
export const LINUX_SERVICE_OPTIONS: { value: string; label: string }[] = [
  { value: 'nginx', label: 'Nginx' },
  { value: 'apache2', label: 'Apache2' },
];

/** A Windows service the bot can update after a certificate renewal — see WindowsServices.KnownServices in the backend. */
export const WINDOWS_SERVICE_OPTIONS: { value: string; label: string }[] = [
  { value: 'iis', label: 'IIS' },
  { value: 'apache2', label: 'Apache2' },
  { value: 'rdgateway', label: 'Remote Desktop Gateway' },
  { value: 'rdsdeployment', label: 'Remote Desktop Services (Connection Broker)' },
];

/**
 * The service options offered for a VM target's OS. Identical for native Azure VMs and Arc-enabled
 * machines — the Apache agent script detects which kind of machine it is at runtime and picks the
 * matching managed-identity endpoint, so nothing here has to care.
 */
export function serviceOptionsForOs(os: VmOs): { value: string; label: string }[] {
  return os === 'windows' ? WINDOWS_SERVICE_OPTIONS : LINUX_SERVICE_OPTIONS;
}

/** Top-level target-type category driving the primary dropdown. */
export type TargetTypeCategory = 'app-service' | 'front-door' | 'app-gateway' | 'api-management' | 'container-apps' | 'aks' | 'virtual-machine';

export const TOP_LEVEL_TARGET_TYPE_OPTIONS: { value: TargetTypeCategory; label: string }[] = [
  { value: 'app-service', label: 'Azure App Service' },
  { value: 'front-door', label: 'Azure Front Door / CDN' },
  { value: 'app-gateway', label: 'Azure Application Gateway' },
  { value: 'api-management', label: 'Azure API Management' },
  { value: 'container-apps', label: 'Azure Container Apps' },
  { value: 'aks', label: 'Azure Kubernetes Service (AKS)' },
  { value: 'virtual-machine', label: 'Virtual Machine' },
];

/** Maps a non-VM top-level category to its underlying target-type string. */
export const NON_VM_CATEGORY_TARGET_TYPES: Record<Exclude<TargetTypeCategory, 'virtual-machine'>, string> = {
  'app-service': TARGET_TYPE_APP_SERVICE,
  'front-door': TARGET_TYPE_FRONT_DOOR,
  'app-gateway': TARGET_TYPE_APP_GATEWAY,
  'api-management': TARGET_TYPE_API_MANAGEMENT,
  'container-apps': TARGET_TYPE_CONTAINER_APPS,
  'aks': TARGET_TYPE_AKS,
};

/** Human-readable labels for every known target-type string. */
export const TARGET_TYPE_LABELS: Record<string, string> = {
  [TARGET_TYPE_APP_SERVICE]: 'Azure App Service',
  [TARGET_TYPE_FRONT_DOOR]: 'Azure Front Door / CDN',
  [TARGET_TYPE_APP_GATEWAY]: 'Azure Application Gateway',
  [TARGET_TYPE_API_MANAGEMENT]: 'Azure API Management',
  [TARGET_TYPE_CONTAINER_APPS]: 'Azure Container Apps',
  [TARGET_TYPE_AKS]: 'Azure Kubernetes Service (AKS)',
  [TARGET_TYPE_ARC_LINUX]: 'Azure Arc — Linux',
  [TARGET_TYPE_ARC_LINUX_NGINX]: 'Azure Arc — Linux (Nginx, legacy)',
  [TARGET_TYPE_ARC_LINUX_APACHE2]: 'Azure Arc — Linux (Apache2, legacy)',
  [TARGET_TYPE_ARC_WINDOWS]: 'Azure Arc — Windows',
  [TARGET_TYPE_ARC_WINDOWS_IIS]: 'Azure Arc — Windows (IIS, legacy)',
  [TARGET_TYPE_AZURE_VM_LINUX]: 'Azure Virtual Machine — Linux',
  [TARGET_TYPE_AZURE_VM_LINUX_NGINX]: 'Azure Virtual Machine — Linux (Nginx, legacy)',
  [TARGET_TYPE_AZURE_VM_LINUX_APACHE2]: 'Azure Virtual Machine — Linux (Apache2, legacy)',
  [TARGET_TYPE_AZURE_VM_WINDOWS]: 'Azure Virtual Machine — Windows',
  [TARGET_TYPE_AZURE_VM_WINDOWS_IIS]: 'Azure Virtual Machine — Windows (IIS, legacy)',
};

/** Returns a human-readable label for any known target-type string, falling back to the raw value. */
export function getTargetTypeLabel(targetType: string): string {
  return TARGET_TYPE_LABELS[targetType] ?? targetType;
}

/** True when the given target-type string represents a virtual machine (Azure or Azure Arc). */
export function isVmTargetType(targetType: string): boolean {
  return (VM_TARGET_TYPES as readonly string[]).includes(targetType);
}

/**
 * Resolves the cascading VM selections (platform, OS) into the final persisted target-type string
 * constant. Always returns a unified type — which service(s) to update is carried separately in
 * Parameters.services (see buildAutomationParameters), never in the type string, on both OSes.
 */
export function resolveVmTargetType(platform: VmPlatform, os: VmOs): string {
  if (platform === 'azure') {
    return os === 'windows' ? TARGET_TYPE_AZURE_VM_WINDOWS : TARGET_TYPE_AZURE_VM_LINUX;
  }

  // platform === 'arc'
  return os === 'windows' ? TARGET_TYPE_ARC_WINDOWS : TARGET_TYPE_ARC_LINUX;
}

/**
 * Decomposes any of the (current or legacy) VM target-type strings back into its platform/OS
 * selections, for rehydrating edit-mode dropdown state. Which Linux service(s) are configured is
 * NOT derivable from the type string alone — see decomposeVmServices, which also needs Parameters.
 */
export function decomposeVmTargetType(targetType: string): { platform: VmPlatform; os: VmOs } {
  switch (targetType) {
    case TARGET_TYPE_AZURE_VM_WINDOWS:
    case TARGET_TYPE_AZURE_VM_WINDOWS_IIS:
      return { platform: 'azure', os: 'windows' };
    case TARGET_TYPE_AZURE_VM_LINUX:
    case TARGET_TYPE_AZURE_VM_LINUX_NGINX:
    case TARGET_TYPE_AZURE_VM_LINUX_APACHE2:
      return { platform: 'azure', os: 'linux' };
    case TARGET_TYPE_ARC_WINDOWS:
    case TARGET_TYPE_ARC_WINDOWS_IIS:
      return { platform: 'arc', os: 'windows' };
    default:
      // TARGET_TYPE_ARC_LINUX and both legacy Arc Linux types, plus any unrecognized value.
      return { platform: 'arc', os: 'linux' };
  }
}

/**
 * Resolves the effective list of services a VM target should update, mirroring the backend's
 * LinuxServices.ResolveServices / WindowsServices.ResolveServices precedence exactly: (1) an
 * explicit `parameters.services` JSON array always wins, even on a legacy-typed row — this is what
 * lets editing an old arc.linux.nginx row add a second service without changing its TargetType;
 * (2) else a legacy per-webserver TargetType implies its single service — on Windows only when a
 * site name is actually configured, since a legacy IIS row with a blank siteName meant "this
 * machine doesn't run IIS"; (3) else — a unified type with no `services` parameter — empty
 * (extension-only delivery, no runCommand).
 */
export function decomposeVmServices(targetType: string, parameters: Record<string, string> | undefined): string[] {
  const raw = parameters?.services;
  if (raw) {
    try {
      const parsed = JSON.parse(raw);
      if (Array.isArray(parsed)) {
        const seen = new Set<string>();
        const result: string[] = [];
        for (const entry of parsed) {
          const trimmed = typeof entry === 'string' ? entry.trim().toLowerCase() : '';
          if (trimmed && !seen.has(trimmed)) {
            seen.add(trimmed);
            result.push(trimmed);
          }
        }
        return result;
      }
    } catch {
      // Malformed JSON — fall through to legacy-type inference, same as the backend.
    }
  }

  if (targetType === TARGET_TYPE_ARC_LINUX_NGINX || targetType === TARGET_TYPE_AZURE_VM_LINUX_NGINX) {
    return ['nginx'];
  }
  if (targetType === TARGET_TYPE_ARC_LINUX_APACHE2 || targetType === TARGET_TYPE_AZURE_VM_LINUX_APACHE2) {
    return ['apache2'];
  }
  if (
    (targetType === TARGET_TYPE_ARC_WINDOWS_IIS || targetType === TARGET_TYPE_AZURE_VM_WINDOWS_IIS) &&
    parameters?.siteName?.trim()
  ) {
    return ['iis'];
  }

  return [];
}

/** Given any known target-type string, returns the top-level category it belongs to. */
export function categoryOfTargetType(targetType: string): TargetTypeCategory {
  if (targetType === TARGET_TYPE_APP_SERVICE) return 'app-service';
  if (targetType === TARGET_TYPE_FRONT_DOOR) return 'front-door';
  if (targetType === TARGET_TYPE_APP_GATEWAY) return 'app-gateway';
  if (targetType === TARGET_TYPE_API_MANAGEMENT) return 'api-management';
  if (targetType === TARGET_TYPE_CONTAINER_APPS) return 'container-apps';
  if (targetType === TARGET_TYPE_AKS) return 'aks';
  return 'virtual-machine';
}

/**
 * Grouped form state for `AutomationTargetFields.vue`, the field set shared by "Add certificate →
 * set up automation" and "Automation → Add/Edit automation" — kept in one place so the two forms
 * can never drift apart again.
 */
export interface AutomationFieldsState {
  targetTypeCategory: TargetTypeCategory;
  vmPlatform: VmPlatform;
  vmOs: VmOs;
  /** Which service(s) to update after each renewal, on either OS — empty means extension-only delivery, no runCommand. */
  vmServices: string[];
  subscriptionId: string;
  resourceGroup: string;
  resourceName: string;
  endpointName: string;
  routeName: string;
  siteName: string;
  /** Windows + Apache2 only: the Windows service name Apache is registered under. Blank uses the backend's "Apache2.4" default. */
  apacheServiceName: string;
  /** Windows + Apache2 only: where the full-chain PEM is written. Blank uses a stable per-certificate default under C:\ProgramData\AutoCert. */
  apacheCertPath: string;
  /** Windows + Apache2 only: where the private-key PEM is written. Blank uses the matching per-certificate default. */
  apacheKeyPath: string;
  sslCertificateName: string;
  certificateSource: 'keyVaultReference' | 'pfx';
  hostName: string;
  hostnameType: 'Proxy' | 'Portal' | 'Management' | 'Scm' | 'DeveloperPortal' | 'ConfigurationApi';
  identityClientId: string;
  defaultSslBinding: boolean;
  negotiateClientCertificate: boolean;
  /** Azure Container Apps only: the Managed Environment name the custom domain certificate is uploaded to. */
  environmentName: string;
  /** Azure Container Apps only: override when the Managed Environment lives in a different resource group than the app; blank defaults to the app's own resource group. */
  environmentResourceGroup: string;
  /** Azure Container Apps only: resource ID of a user-assigned managed identity, or blank for the environment's system-assigned identity — only meaningful with the "keyVaultReference" certificate source. */
  containerAppsIdentity: string;
  /** AKS only: the Kubernetes namespace the SecretProviderClass (and its synced Secret) live in. */
  kubernetesNamespace: string;
  /** AKS only: name of the SecretProviderClass custom resource to create/update. */
  secretProviderClassName: string;
  /** AKS only: name of the Kubernetes Secret the CSI driver syncs the certificate into — what the Ingress's tls.secretName should reference. */
  secretName: string;
}

export function createDefaultAutomationFieldsState(): AutomationFieldsState {
  return {
    targetTypeCategory: TOP_LEVEL_TARGET_TYPE_OPTIONS[0].value,
    vmPlatform: 'azure',
    vmOs: 'windows',
    vmServices: [],
    subscriptionId: '',
    resourceGroup: '',
    resourceName: '',
    endpointName: '',
    routeName: '',
    siteName: '',
    apacheServiceName: '',
    apacheCertPath: '',
    apacheKeyPath: '',
    sslCertificateName: '',
    certificateSource: 'keyVaultReference',
    hostName: '',
    hostnameType: 'Proxy',
    identityClientId: '',
    defaultSslBinding: false,
    negotiateClientCertificate: false,
    environmentName: '',
    environmentResourceGroup: '',
    containerAppsIdentity: '',
    kubernetesNamespace: '',
    secretProviderClassName: '',
    secretName: '',
  };
}
