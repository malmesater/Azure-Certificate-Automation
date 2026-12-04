<script setup lang="ts">
import { ShieldCheck, ShieldOff } from 'lucide-vue-next';

/** "12 managed · 3 not managed" pill shown at the end of the `StatusSummaryBar`. */
defineProps<{
  managed: number;
  notManaged: number;
}>();
</script>

<template>
  <div class="managed-split" title="Managed vs. not managed">
    <span class="managed-split__part">
      <ShieldCheck :size="14" aria-hidden="true" />
      <strong>{{ managed }}</strong> managed
    </span>
    <span class="managed-split__part">
      <ShieldOff :size="14" aria-hidden="true" />
      <strong>{{ notManaged }}</strong> not managed
    </span>
  </div>
</template>
