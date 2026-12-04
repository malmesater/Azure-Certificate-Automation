<script setup lang="ts">
import { computed } from 'vue';

import { LoaderCircle } from 'lucide-vue-next';

import type { CertificateRenewalItem } from '@/api/types';
import { RENEWAL_KIND_TO_VISUAL_TIER, VISUAL_TIER_TO_CSS_CLASS, VISUAL_TIER_TO_ICON, type RenewalStatusKind } from '@/utils/status';

import StatusPill from '@/components/StatusPill.vue';

/**
 * Status-column cell for the certificates table. Renders the joined `CertificateRenewalItem` for
 * a certificate, or `null` when `GET /api/renewals` has no matching row yet — in which case a
 * client-only "Unknown" fallback pill is shown (see plan §3, "no new backend state").
 */
const props = defineProps<{
  renewal: CertificateRenewalItem | null;
  /**
   * True while a manual "Renew" for this certificate is in flight. A manual renew bypasses the
   * scheduler orchestration that normally owns this row's status, so nothing clears a stale
   * failed/error state on its own the instant a fresh attempt starts — this override hides it
   * client-side for the duration of the request instead.
   */
  overrideRunning?: boolean;
}>();

const kind = computed<RenewalStatusKind>(() => (props.renewal?.statusKind as RenewalStatusKind) ?? 'unknown');
const visualTier = computed(() => (props.overrideRunning ? 'info' : (RENEWAL_KIND_TO_VISUAL_TIER[kind.value] ?? 'muted')));
const cssTier = computed(() => (props.overrideRunning ? 'running' : VISUAL_TIER_TO_CSS_CLASS[visualTier.value].replace('tier-', '')));
const icon = computed(() => (props.overrideRunning ? LoaderCircle : VISUAL_TIER_TO_ICON[visualTier.value]));
const label = computed(() => (props.overrideRunning ? 'Renewing…' : (props.renewal?.status ?? 'Unknown')));
const tooltip = computed(() => (props.overrideRunning ? undefined : props.renewal?.message || undefined));
const subText = computed(() => {
  if (props.overrideRunning || !props.renewal) return '';
  if (props.renewal.nextCheck) return `Next check: ${formatDateTime(props.renewal.nextCheck)}`;
  if (props.renewal.lastCheckedAt) return `Last checked: ${formatDateTime(props.renewal.lastCheckedAt)}`;
  return '';
});

function formatDateTime(value?: string | null): string {
  if (!value) return '—';
  return new Date(value).toLocaleString(undefined, {
    year: 'numeric',
    month: 'short',
    day: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  });
}
</script>

<template>
  <div>
    <StatusPill :tier="cssTier" :label="label" :tooltip="tooltip" :icon="icon" />
    <span v-if="subText" class="cell-subtext">{{ subText }}</span>
  </div>
</template>
