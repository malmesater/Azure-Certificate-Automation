import type { CertificateItem, CertificateRenewalItem } from '@/api/types';
import type { SummaryTier } from '@/utils/status';

export type CertificateStatusKind = 'valid' | 'warning' | 'expired' | 'disabled';

export interface CertificateStatus {
  kind: CertificateStatusKind;
  label: string;
}

/**
 * "Managed" is not a stored field — it's derived exactly like the backend does in
 * CertificateRenewalStateEvaluator.cs: issued by this endpoint AND the same ACME endpoint.
 */
export function isManaged(certificate: CertificateItem): boolean {
  return certificate.isIssuedByAutoCert && certificate.isSameEndpoint;
}

/**
 * Maps a certificate (+ optional joined renewal record) to one of the four summary-bar tiers,
 * per docs/features/web-ui/ui-overhaul-plan.md §3. This is a presentation-layer mapping only —
 * it does not change `getCertificateStatus`.
 */
export function toSummaryTier(certificate: CertificateItem, renewal?: CertificateRenewalItem | null): SummaryTier {
  const status = getCertificateStatus(certificate);

  if (status.kind === 'disabled') {
    return 'info';
  }

  if (status.kind === 'expired') {
    return 'failed';
  }

  if (!isManaged(certificate)) {
    return 'info';
  }

  if (renewal?.statusKind === 'attention') {
    return 'failed';
  }

  if (status.kind === 'warning') {
    return 'warning';
  }

  return 'valid';
}

const WARNING_WINDOW_DAYS = 14;

export function getCertificateStatus(certificate: CertificateItem): CertificateStatus {
  if (!certificate.enabled) {
    return { kind: 'disabled', label: 'Disabled' };
  }

  const daysRemaining = getValidityDays(certificate);

  if (daysRemaining <= 0) {
    return { kind: 'expired', label: 'Expired' };
  }

  if (daysRemaining <= WARNING_WINDOW_DAYS) {
    return { kind: 'warning', label: `Expires in ${daysRemaining}d` };
  }

  return { kind: 'valid', label: 'Valid' };
}

export function getValidityDays(certificate: CertificateItem): number {
  const millisecondsRemaining = new Date(certificate.expiresOn).getTime() - Date.now();
  return Math.ceil(millisecondsRemaining / (1000 * 60 * 60 * 24));
}

export function formatDate(value?: string | null): string {
  if (!value) return '—';
  return new Date(value).toLocaleDateString(undefined, { year: 'numeric', month: 'short', day: 'numeric' });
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
