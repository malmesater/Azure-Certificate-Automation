<script setup lang="ts">
import { LoaderCircle } from 'lucide-vue-next';

import { SUMMARY_TIER_META, type SummaryCounts, type SummaryTier } from '@/utils/status';

import ManagedSplit from '@/components/ManagedSplit.vue';
import SummaryTile from '@/components/SummaryTile.vue';

/**
 * Presentational, entity-agnostic filter/summary bar. Never fetches, never knows about
 * certificates/automations/Entra objects — see docs/features/web-ui/ui-overhaul-plan.md §4.
 * `modelValue === null` is the default ("All" — show everything). Clicking the already-active
 * tile toggles back to `null` (handled by the parent's `useEntitySummary().setTier`).
 */
defineProps<{
  counts: SummaryCounts;
  modelValue: SummaryTier | null;
  loading?: boolean;
}>();

const emit = defineEmits<{ 'update:modelValue': [SummaryTier | null] }>();

function handleTileClick(tier: SummaryTier) {
  emit('update:modelValue', tier);
}
</script>

<template>
  <div class="summary-bar" role="tablist" aria-label="Filter by status">
    <template v-if="loading">
      <div class="empty-state" style="padding: var(--space-3) var(--space-4)">
        <LoaderCircle class="spin" :size="18" aria-hidden="true" />
      </div>
    </template>
    <template v-else>
      <SummaryTile
        v-for="meta in SUMMARY_TIER_META"
        :key="meta.tier"
        :tier="meta.tier"
        :label="meta.label"
        :icon="meta.icon"
        :count="counts[meta.tier]"
        :active="modelValue === meta.tier"
        @click="handleTileClick(meta.tier)"
      />

      <ManagedSplit :managed="counts.managed" :not-managed="counts.notManaged" />
    </template>
  </div>
</template>
