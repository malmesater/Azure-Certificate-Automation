import { computed, ref, type Ref } from 'vue';

import type { SummaryCounts, SummaryTier } from '@/utils/status';

/**
 * Generic aggregation + filtering composable reused by every list view (Certificates, Automation,
 * App Registrations, App Proxies). See docs/features/web-ui/ui-overhaul-plan.md §4.
 *
 * Counts are always derived from the *unfiltered* `items` list, so the summary bar stays stable
 * while a tier filter is active. `activeTier === null` means "All" (the default) — the summary
 * bar's implicit reset state. The returned `filtered` list is meant to be composed with the
 * view's existing text-query filter (tier filter first, then query).
 */
export function useEntitySummary<T>(items: Ref<T[]>, classify: (item: T) => SummaryTier, isManaged: (item: T) => boolean) {
  const activeTier = ref<SummaryTier | null>(null);

  const counts = computed<SummaryCounts>(() => {
    const result: SummaryCounts = {
      valid: 0,
      warning: 0,
      failed: 0,
      info: 0,
      managed: 0,
      notManaged: 0,
      total: items.value.length,
    };

    for (const item of items.value) {
      result[classify(item)] += 1;

      if (isManaged(item)) {
        result.managed += 1;
      } else {
        result.notManaged += 1;
      }
    }

    return result;
  });

  const filtered = computed(() => (activeTier.value ? items.value.filter((item) => classify(item) === activeTier.value) : items.value));

  function setTier(tier: SummaryTier | null) {
    activeTier.value = activeTier.value === tier ? null : tier;
  }

  return { activeTier, counts, filtered, setTier };
}
