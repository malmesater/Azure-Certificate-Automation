<script setup lang="ts">
import { computed } from 'vue';
import type { Component } from 'vue';

import type { SummaryTier } from '@/utils/status';

/** Single clickable count tile in the `StatusSummaryBar`. */
const props = defineProps<{
  tier: SummaryTier;
  label: string;
  icon: Component;
  count: number;
  active: boolean;
}>();

const emit = defineEmits<{ click: [] }>();

const disabled = computed(() => props.count === 0);
const tierClass = computed(() => `tier-${props.tier}`);
</script>

<template>
  <button
    type="button"
    role="tab"
    class="summary-tile"
    :class="tierClass"
    :aria-pressed="active"
    :disabled="disabled"
    @click="emit('click')"
  >
    <span class="summary-tile__count">{{ count }}</span>
    <span class="summary-tile__label">
      <component :is="icon" :size="12" aria-hidden="true" />
      {{ label }}
    </span>
  </button>
</template>
