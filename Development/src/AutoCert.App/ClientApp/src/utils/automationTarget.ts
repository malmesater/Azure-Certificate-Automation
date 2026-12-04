/**
 * The rules an automation (distribution target) form has to apply, in one place: which target type
 * the cascading dropdowns resolve to, what the resource-name field is called, which fields are
 * required, and how the per-target-type `parameters` bag is built.
 *
 * Shared by "Add certificate → set up automation" (`AddCertificateDialog.vue`) and
 * "Automation → Add/Edit automation" (`AddDistributionTargetDialog.vue`) so the two can never drift
 * apart — the field set they render already comes from the same `AutomationTargetFields.vue`.
 */
import {
  NON_VM_CATEGORY_TARGET_TYPES,
  resolveVmTargetType,
  type AutomationFieldsState,
  type TargetTypeCategory,
} from '@/utils/targetTypes';

/** The target-type string these cascading selections resolve to. */
export function resolveAutomationTargetType(fields: AutomationFieldsState): string {
  return fields.targetTypeCategory === 'virtual-machine'
    ? resolveVmTargetType(fields.vmPlatform, fields.vmOs)
    : NON_VM_CATEGORY_TARGET_TYPES[fields.targetTypeCategory as Exclude<TargetTypeCategory, 'virtual-machine'>];
}

/** What the single "resource name" field is actually called for the selected target type. */
export function resolveResourceNameLabel(fields: AutomationFieldsState): string {
  switch (fields.targetTypeCategory) {
    case 'front-door':
      return 'Profile name';
    case 'app-gateway':
      return 'Application Gateway name';
    case 'api-management':
      return 'API Management service name';
    case 'container-apps':
      return 'Container App name';
    case 'aks':
      return 'AKS cluster name';
    case 'virtual-machine':
      return fields.vmPlatform === 'arc' ? 'Machine name' : 'Virtual machine name';
    default:
      return 'Site name';
  }
}

/**
 * The first required field that is still blank.
 *
 * `resourceName` is reported on its own because its wording depends on the caller's label; every
 * other issue carries a ready sentence with a lowercase first word, so a caller can either prefix
 * it ("Automation: …") or capitalise it and use it as-is.
 */
export type AutomationValidationIssue = { kind: 'resourceName' } | { kind: 'message'; text: string };

export function findAutomationIssue(fields: AutomationFieldsState): AutomationValidationIssue | null {
  const message = (text: string): AutomationValidationIssue => ({ kind: 'message', text });
  const category = fields.targetTypeCategory;

  if (!fields.resourceGroup.trim()) {
    return message('resource group is required.');
  }

  if (!fields.resourceName.trim()) {
    return { kind: 'resourceName' };
  }

  if (category === 'front-door') {
    if (!fields.endpointName.trim()) return message('endpoint name is required.');
    if (!fields.routeName.trim()) return message('route name is required.');
  }

  if (category === 'app-gateway' && !fields.sslCertificateName.trim()) {
    return message('SSL certificate name is required.');
  }

  if (category === 'api-management' && !fields.hostName.trim()) {
    return message('custom domain hostname is required.');
  }

  if (category === 'container-apps' && !fields.environmentName.trim()) {
    return message('Managed Environment name is required.');
  }

  if (category === 'aks') {
    if (!fields.kubernetesNamespace.trim()) return message('Kubernetes namespace is required.');
    if (!fields.secretProviderClassName.trim()) return message('SecretProviderClass name is required.');
    if (!fields.secretName.trim()) return message('Kubernetes Secret name is required.');
    if (!fields.identityClientId.trim()) return message('workload identity client ID is required.');
  }

  if (category === 'virtual-machine' && fields.vmOs === 'windows' && fields.vmServices.includes('iis') && !fields.siteName.trim()) {
    // IIS binds by thumbprint, so unlike Apache the script can't work out for itself what to act
    // on — mirrors the same check in DistributionRegistrationService.
    return message('IIS site name is required.');
  }

  return null;
}

/**
 * The per-target-type `parameters` bag sent to the API. Optional values are omitted rather than
 * sent blank — each distributor treats a missing key as its own documented default.
 */
export function buildAutomationParameters(fields: AutomationFieldsState): Record<string, string> {
  switch (fields.targetTypeCategory) {
    case 'front-door':
      return { endpointName: fields.endpointName.trim(), routeName: fields.routeName.trim() };

    case 'app-gateway':
      return { sslCertificateName: fields.sslCertificateName.trim(), certificateSource: fields.certificateSource };

    case 'api-management':
      return {
        hostName: fields.hostName.trim(),
        hostnameType: fields.hostnameType,
        certificateSource: fields.certificateSource,
        // Omitted when left blank: the distributor treats a missing identityClientId as
        // "use the service's system-assigned identity".
        ...(fields.identityClientId.trim() ? { identityClientId: fields.identityClientId.trim() } : {}),
        defaultSslBinding: String(fields.defaultSslBinding),
        negotiateClientCertificate: String(fields.negotiateClientCertificate),
      };

    case 'container-apps':
      return {
        environmentName: fields.environmentName.trim(),
        certificateSource: fields.certificateSource,
        // Omitted when left blank: the distributor treats a missing environmentResourceGroup as
        // "same resource group as the Container App".
        ...(fields.environmentResourceGroup.trim() ? { environmentResourceGroup: fields.environmentResourceGroup.trim() } : {}),
        // Omitted when left blank: the distributor treats a missing identity as "use the
        // environment's system-assigned identity".
        ...(fields.containerAppsIdentity.trim() ? { identity: fields.containerAppsIdentity.trim() } : {}),
      };

    case 'aks':
      return {
        namespace: fields.kubernetesNamespace.trim(),
        secretProviderClassName: fields.secretProviderClassName.trim(),
        secretName: fields.secretName.trim(),
        identityClientId: fields.identityClientId.trim(),
      };

    case 'virtual-machine': {
      // Empty means "no service checked" on either OS — the Key Vault extension alone keeps the
      // machine's certificate store up to date and no runCommand runs at all. Omit the key
      // entirely rather than sending an empty array, so the row reads the same as one written
      // before this parameter existed.
      if (fields.vmServices.length === 0) {
        return {};
      }

      const vmParameters: Record<string, string> = { services: JSON.stringify(fields.vmServices) };

      if (fields.vmOs === 'linux') {
        return vmParameters;
      }

      if (fields.vmServices.includes('iis')) {
        vmParameters.siteName = fields.siteName.trim();
        if (fields.hostName.trim()) {
          vmParameters.hostName = fields.hostName.trim();
        }
      }

      // Apache's three settings are all optional overrides — the distributor substitutes a
      // documented default for each when the key is absent, so a blank field must not be sent.
      if (fields.vmServices.includes('apache2')) {
        if (fields.apacheServiceName.trim()) vmParameters['apache2.serviceName'] = fields.apacheServiceName.trim();
        if (fields.apacheCertPath.trim()) vmParameters['apache2.certPath'] = fields.apacheCertPath.trim();
        if (fields.apacheKeyPath.trim()) vmParameters['apache2.keyPath'] = fields.apacheKeyPath.trim();
      }

      return vmParameters;
    }

    default:
      return {};
  }
}
