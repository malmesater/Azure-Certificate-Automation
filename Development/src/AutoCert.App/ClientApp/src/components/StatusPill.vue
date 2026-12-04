<script setup lang="ts">
import { computed } from 'vue';
import type { Component } from 'vue';

/**
 * Shared dumb badge — entity-agnostic. Every status badge in the app (certificate health,
 * automation outcome, Entra credential status, renewal lifecycle) renders through this component
 * so they share one visual language (see docs/features/web-ui/ui-overhaul-plan.md §4).
 */
const props = defineProps<{
  /** CSS tier suffix, e.g. 'valid' | 'warning' | 'failed' | 'info' | 'muted'. */
  tier: string;
  label: string;
  tooltip?: string | null;
  icon?: Component | null;
}>();

const tierClass = computed(() => `tier-${props.tier}`);
</script>

<template>
  <span class="status-pill" :class="tierClass" :title="tooltip || undefined">
    <component :is="icon" v-if="icon" :size="12" :class="{ spin: tier === 'running' }" aria-hidden="true" />
    <span v-else class="badge__dot" aria-hidden="true" />
    {{ label }}
  </span>
</template>
