import { AlertTriangle, CheckCircle2, CircleDashed, Info, XCircle } from 'lucide-vue-next';
import type { Component } from 'vue';

/**
 * The four semantic tiers shown in the `StatusSummaryBar` (see
 * docs/features/web-ui/ui-overhaul-plan.md §3). `null` (not part of this union) means "All" /
 * no filter applied — it is represented separately in `useEntitySummary`.
 */
export type SummaryTier = 'valid' | 'warning' | 'failed' | 'info';

export interface SummaryCounts {
  valid: number;
  warning: number;
  failed: number;
  info: number;
  managed: number;
  notManaged: number;
  total: number;
}

export interface SummaryTierMeta {
  tier: SummaryTier;
  label: string;
  icon: Component;
}

/** Metadata (label + icon) for each summary tier, in display order. */
export const SUMMARY_TIER_META: SummaryTierMeta[] = [
  { tier: 'valid', label: 'Valid', icon: CheckCircle2 },
  { tier: 'warning', label: 'Warning', icon: AlertTriangle },
  { tier: 'failed', label: 'Failed', icon: XCircle },
  { tier: 'info', label: 'Informational', icon: Info },
];

/**
 * The renewal lifecycle vocabulary served by `GET /api/renewals` (see
 * `CertificateRenewalStateEvaluator.cs`), plus the client-only `Unknown` fallback used when a
 * certificate has no matching renewal record yet. `statusKind` drives the `RenewalStatusCell`
 * pill colour via `RENEWAL_KIND_TO_VISUAL_TIER`.
 */
export type RenewalStatusKind = 'scheduled' | 'active' | 'pending' | 'attention' | 'disabled' | 'neutral' | 'unknown';

/** Visual tier a `RenewalStatusCell` pill renders in, per the plan's §3 mapping. */
export type RenewalVisualTier = 'success' | 'info' | 'danger' | 'muted';

export const RENEWAL_KIND_TO_VISUAL_TIER: Record<RenewalStatusKind, RenewalVisualTier> = {
  scheduled: 'success',
  active: 'success',
  pending: 'info',
  attention: 'danger',
  disabled: 'muted',
  neutral: 'muted',
  unknown: 'muted',
};

/** Maps a `RenewalVisualTier` to the CSS class suffix used by `.status-pill.tier-*`. */
export const VISUAL_TIER_TO_CSS_CLASS: Record<RenewalVisualTier, string> = {
  success: 'tier-valid',
  info: 'tier-info',
  danger: 'tier-failed',
  muted: 'tier-muted',
};

/** Maps a `RenewalVisualTier` to a lucide icon, so status is never colour-only (WCAG). */
export const VISUAL_TIER_TO_ICON: Record<RenewalVisualTier, Component> = {
  success: CheckCircle2,
  info: Info,
  danger: AlertTriangle,
  muted: CircleDashed,
};

/** CSS class suffix (`.status-pill.tier-*`) for a `SummaryTier`. */
export function summaryTierClass(tier: SummaryTier): string {
  return `tier-${tier}`;
}
