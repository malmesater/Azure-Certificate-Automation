import type { EntraCredentialKind, EntraCredentialSummary, EntraCredentialTargetItem } from '@/api/types';
import type { SummaryTier } from '@/utils/status';

export type EntraCredentialStatusKind = 'valid' | 'warning' | 'failed' | 'waiting' | 'disabled' | 'running';

export interface EntraCredentialStatus {
  kind: EntraCredentialStatusKind;
  label: string;
}

/** Managed = owned by the bot (`isOwnedByBot`) for App Registration / App Proxy items. */
export function isManaged(item: { isOwnedByBot: boolean }): boolean {
  return item.isOwnedByBot;
}

/**
 * Maps an App Registration / App Proxy application (the list rows on those two pages) to one of
 * the four summary-bar tiers, per plan §3 ("credential in date, not expiring" / "expiring within
 * rotateWithinDays" / "Failed" / "disabled or not registered"). Since these rows don't carry a
 * rotation target directly, this is derived from ownership + soonest credential expiry rather
 * than `EntraCredentialTargetItem.lastOutcome`.
 */
const EXPIRY_WARNING_WINDOW_DAYS = 30;

export function toSummaryTier(item: {
  isOwnedByBot: boolean;
  secrets: EntraCredentialSummary[];
  certificates: EntraCredentialSummary[];
}): SummaryTier {
  if (!isManaged(item)) {
    return 'info';
  }

  const soonestExpiry = getSoonestExpiry(item);

  if (!soonestExpiry) {
    return 'warning';
  }

  const daysRemaining = Math.ceil((new Date(soonestExpiry).getTime() - Date.now()) / (1000 * 60 * 60 * 24));

  if (daysRemaining <= 0) {
    return 'failed';
  }

  if (daysRemaining <= EXPIRY_WARNING_WINDOW_DAYS) {
    return 'warning';
  }

  return 'valid';
}

/** Maps an individual Entra credential rotation target to one of the four summary-bar tiers. */
export function toCredentialTargetSummaryTier(target: EntraCredentialTargetItem): SummaryTier {
  const status = getEntraCredentialStatus(target);

  if (status.kind === 'disabled') {
    return 'info';
  }

  if (status.kind === 'failed') {
    return 'failed';
  }

  if (status.kind === 'warning' || status.kind === 'waiting') {
    return 'warning';
  }

  return 'valid';
}

/**
 * Status is derived from how close `currentExpiresAtUtc` is to `rotateWithinDays`, not from
 * `lastOutcome` alone — the bot evaluates every enabled target daily, so "Skipped" (nothing due
 * yet) is the routine, healthy state on most days rather than something worth flagging.
 */
export function getEntraCredentialStatus(target: EntraCredentialTargetItem): EntraCredentialStatus {
  if (!target.enabled) {
    return { kind: 'disabled', label: 'Disabled' };
  }

  if (target.lastOutcome === 'Failed') {
    return { kind: 'failed', label: 'Failed' };
  }

  if (!target.currentExpiresAtUtc) {
    return { kind: 'waiting', label: 'Not yet rotated' };
  }

  const daysRemaining = getValidityDays(target);

  if (daysRemaining <= 0) {
    return { kind: 'warning', label: 'Expired' };
  }

  if (target.pendingRemovalKeyId) {
    return { kind: 'valid', label: 'Rotated (cleanup pending)' };
  }

  if (daysRemaining <= target.rotateWithinDays) {
    return { kind: 'warning', label: `Rotates in ${daysRemaining}d` };
  }

  // Distinguishes "just rotated" from the steady-state "been valid for a while" — same tier
  // (green), different label, mirroring how Automation distinguishes Succeeded from Up to date.
  return target.lastOutcome === 'Succeeded' ? { kind: 'valid', label: 'Succeeded' } : { kind: 'valid', label: 'Valid' };
}

const ENTRA_STATUS_PRIORITY: Record<EntraCredentialStatusKind, number> = {
  running: 0,
  failed: 1,
  warning: 2,
  waiting: 3,
  valid: 4,
  disabled: 5,
};

/**
 * Row-level status for the Entra ID Applications / App Proxies list tables, where one row (an
 * application/service principal) can have zero, one, or several rotation targets registered
 * against it. Rolls those up to the single most urgent status, in priority order: a running
 * manual rotation always wins, then failed, then warning/waiting, then valid, then disabled — so a
 * failing certificate rotation is never hidden behind an unrelated healthy secret rotation on the
 * same object.
 */
export function getEntraRowStatus(targets: EntraCredentialTargetItem[], isBusy: boolean): EntraCredentialStatus {
  if (isBusy) {
    return { kind: 'running', label: 'Running' };
  }

  if (targets.length === 0) {
    return { kind: 'waiting', label: 'Not managed' };
  }

  return targets
    .map(getEntraCredentialStatus)
    .reduce((worst, current) => (ENTRA_STATUS_PRIORITY[current.kind] < ENTRA_STATUS_PRIORITY[worst.kind] ? current : worst));
}

export function getValidityDays(target: EntraCredentialTargetItem): number {
  const millisecondsRemaining = new Date(target.currentExpiresAtUtc as string).getTime() - Date.now();
  return Math.ceil(millisecondsRemaining / (1000 * 60 * 60 * 24));
}

/** Must match GraphEntraDirectoryService.RemovalGraceDays. */
const REMOVAL_GRACE_DAYS = 10;

/** Formats the date the previous credential will actually be removed from Graph — its own expiry plus the grace period. */
export function formatPendingRemovalDate(pendingRemovalExpiresAtUtc?: string | null): string {
  if (!pendingRemovalExpiresAtUtc) return '—';
  const removalDate = new Date(pendingRemovalExpiresAtUtc);
  removalDate.setUTCDate(removalDate.getUTCDate() + REMOVAL_GRACE_DAYS);
  return formatDateTime(removalDate.toISOString());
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

const CREDENTIAL_KIND_LABELS: Record<EntraCredentialKind, string> = {
  AppRegistration: 'App Registration',
  EnterpriseApplication: 'Enterprise Application',
};

export function getCredentialKindLabel(kind: EntraCredentialKind): string {
  return CREDENTIAL_KIND_LABELS[kind];
}

/** The soonest credential expiry (secret or certificate) on an object, or `null` if it has none. */
export function getSoonestExpiry(item: { secrets: EntraCredentialSummary[]; certificates: EntraCredentialSummary[] }): string | null {
  const endDates = [...item.secrets, ...item.certificates]
    .map((credential) => credential.endDateTime)
    .filter((endDateTime): endDateTime is string => Boolean(endDateTime));

  if (endDates.length === 0) {
    return null;
  }

  return endDates.reduce((soonest, current) => (new Date(current).getTime() < new Date(soonest).getTime() ? current : soonest));
}
