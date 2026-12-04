import type { DistributionTargetItem } from '@/api/types';
import type { SummaryTier } from '@/utils/status';
import { categoryOfTargetType, decomposeVmServices, decomposeVmTargetType, getTargetTypeLabel, isVmTargetType, resolveVmTargetType } from '@/utils/targetTypes';

export type AutomationStatusKind = 'valid' | 'warning' | 'failed' | 'waiting' | 'disabled' | 'running';

export interface AutomationStatus {
  kind: AutomationStatusKind;
  label: string;
}

/** Every distribution target row is by definition registered — "managed" maps to `enabled`. */
export function isManaged(target: DistributionTargetItem): boolean {
  return target.enabled;
}

/** Maps an automation target to one of the four summary-bar tiers (plan §3). */
export function toSummaryTier(target: DistributionTargetItem): SummaryTier {
  if (!target.enabled) {
    return 'info';
  }

  if (target.lastOutcome === 'Failed') {
    return 'failed';
  }

  if (target.lastOutcome === 'Running' || target.lastOutcome === 'InProgress') {
    return 'info';
  }

  if (!target.lastOutcome) {
    return 'warning';
  }

  return 'valid';
}

const ERROR_PREVIEW_LENGTH = 80;

export function getAutomationStatus(target: DistributionTargetItem): AutomationStatus {
  if (!target.enabled) {
    return { kind: 'disabled', label: 'Disabled' };
  }

  if (target.lastOutcome === 'Running') {
    return { kind: 'running', label: 'Running' };
  }

  if (target.lastOutcome === 'InProgress') {
    return { kind: 'waiting', label: 'Waiting on Azure' };
  }

  if (target.lastOutcome === 'Failed') {
    return { kind: 'failed', label: 'Failed' };
  }

  if (target.lastOutcome === 'Skipped') {
    return { kind: 'valid', label: 'Up to date' };
  }

  if (target.lastOutcome === 'Succeeded') {
    return { kind: 'valid', label: 'Succeeded' };
  }

  return { kind: 'waiting', label: 'Waiting' };
}

/** True whenever a manual push is possible: any state except while one is already in flight (actively running, or waiting on a long-running Azure operation). A Succeeded target still qualifies — a service ticked afterwards, or a fix made on the server, is only picked up by pushing again. */
export function canRedistribute(target: DistributionTargetItem): boolean {
  return target.lastOutcome !== 'Running' && target.lastOutcome !== 'InProgress';
}

export function previewError(error?: string | null): string {
  if (!error) return '';
  return error.length > ERROR_PREVIEW_LENGTH ? `${error.slice(0, ERROR_PREVIEW_LENGTH)}…` : error;
}

export function formatDateTime(value?: string | null): string {
  if (!value) return '—';
  return new Date(value).toLocaleString(undefined, {
    year: 'numeric',
    month: 'short',
    day: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  });
}

/** Every automation pushing to one resource — the Automation page's "By resource" row, mirroring how the Entra pages show one row per application with all of its credentials inside. */
export interface AutomationGroup {
  key: string;
  targetType: string;
  /** What kind of resource this is, for display — e.g. "Azure API Management", or the VM/Arc machine's unified type label. */
  label: string;
  subscriptionId: string;
  resourceGroup: string;
  resourceName: string;
  targets: DistributionTargetItem[];
}

/**
 * The kind of Azure resource a target type points at. Several target types can name the same
 * resource: a VM or Arc machine has a unified type ("azure.vm.windows") and legacy per-web-server
 * ones ("azure.vm.windows.iis") — they're all still that one machine, so they group together.
 * An Azure VM and an Arc machine are different resource types, so those stay apart.
 */
function resourceKindOf(targetType: string): string {
  if (isVmTargetType(targetType)) {
    const { platform, os } = decomposeVmTargetType(targetType);
    return `vm:${platform}:${os}`;
  }
  return categoryOfTargetType(targetType);
}

function resourceKindLabel(targetType: string): string {
  if (isVmTargetType(targetType)) {
    const { platform, os } = decomposeVmTargetType(targetType);
    return getTargetTypeLabel(resolveVmTargetType(platform, os));
  }
  return getTargetTypeLabel(targetType);
}

/**
 * Groups automations by the resource they push to — one row per App Service site, gateway, API
 * Management service, Front Door profile, Container App, AKS cluster or VM/Arc machine, however
 * many certificates go to it. Same kind of resource + subscription + resource group + name is one
 * resource; comparisons ignore case, like Azure resource IDs do. A blank subscription ("this bot's
 * own") only groups with other blank ones — the page can't tell which subscription that is.
 */
export function groupAutomationsByResource(targets: DistributionTargetItem[]): AutomationGroup[] {
  const groups = new Map<string, AutomationGroup>();

  for (const target of targets) {
    const key = [resourceKindOf(target.targetType), target.subscriptionId ?? '', target.resourceGroup ?? '', target.resourceName ?? '']
      .map((part) => part.toLowerCase())
      .join('|');
    let group = groups.get(key);
    if (!group) {
      group = {
        key,
        targetType: target.targetType,
        label: resourceKindLabel(target.targetType),
        subscriptionId: target.subscriptionId ?? '',
        resourceGroup: target.resourceGroup ?? '',
        resourceName: target.resourceName ?? '',
        targets: [],
      };
      groups.set(key, group);
    }
    group.targets.push(target);
  }

  for (const group of groups.values()) {
    group.targets.sort((a, b) => a.certificateName.localeCompare(b.certificateName));
  }

  return [...groups.values()];
}

/** Most to least urgent — a resource row shows its most urgent automation's status. */
const GROUP_STATUS_PRIORITY: AutomationStatusKind[] = ['failed', 'running', 'warning', 'waiting', 'valid', 'disabled'];

/**
 * One status for a whole resource row: the most urgent of its automations', with a count when
 * only some of them are in that state (e.g. "1 of 3 failed"), so a single failing certificate on
 * a busy resource still stands out.
 */
export function getGroupStatus(statuses: AutomationStatus[]): AutomationStatus {
  const worst = GROUP_STATUS_PRIORITY.find((kind) => statuses.some((status) => status.kind === kind)) ?? 'waiting';
  const matching = statuses.filter((status) => status.kind === worst);
  if (statuses.length <= 1 || matching.length === statuses.length) {
    return matching[0] ?? { kind: 'waiting', label: 'Waiting' };
  }
  return { kind: worst, label: `${matching.length} of ${statuses.length} ${matching[0].label.toLowerCase()}` };
}

/** The most recent run across a resource's automations. */
export function latestRun(targets: DistributionTargetItem[]): string | null {
  return targets.reduce<string | null>((latest, target) => {
    if (!target.lastRunUtc) return latest;
    return !latest || target.lastRunUtc > latest ? target.lastRunUtc : latest;
  }, null);
}

const SERVICE_LABELS: Record<string, string> = { iis: 'IIS', apache2: 'Apache2', nginx: 'Nginx', rdgateway: 'Remote Desktop Gateway', rdsdeployment: 'Remote Desktop Services' };

/**
 * What a certificate is used FOR on its resource, in one short line — what tells several
 * certificates on the same server or service apart in the "By resource" drawer (which IIS site,
 * which hostname, which SSL certificate slot, which Kubernetes secret). Null when the target type
 * has nothing beyond the certificate's own DNS names to show (App Service).
 */
export function describeTargetUse(target: DistributionTargetItem): string | null {
  const p = target.parameters ?? {};

  if (isVmTargetType(target.targetType)) {
    const services = decomposeVmServices(target.targetType, p);
    if (services.length === 0) {
      return 'Certificate store only (no service updated)';
    }
    return services
      .map((service) => {
        if (service === 'iis' && p.siteName) {
          return `IIS site "${p.siteName}"${p.hostName ? ` (${p.hostName})` : ''}`;
        }
        return SERVICE_LABELS[service] ?? service;
      })
      .join(' · ');
  }

  switch (categoryOfTargetType(target.targetType)) {
    case 'app-gateway':
      return p.sslCertificateName ? `SSL certificate "${p.sslCertificateName}"` : null;
    case 'api-management':
      return p.hostName ? `${p.hostnameType && p.hostnameType !== 'Proxy' ? p.hostnameType : 'Gateway'} hostname ${p.hostName}` : null;
    case 'front-door':
      return p.endpointName ? `Endpoint ${p.endpointName}${p.routeName ? ` · route ${p.routeName}` : ''}` : null;
    case 'container-apps':
      return p.environmentName ? `Environment ${p.environmentName}` : null;
    case 'aks':
      return p.namespace || p.secretName ? `Secret ${[p.namespace, p.secretName].filter(Boolean).join('/')}` : null;
    default:
      return null;
  }
}
