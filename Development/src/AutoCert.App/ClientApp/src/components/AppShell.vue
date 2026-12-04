<script setup lang="ts">
import AppNav from '@/components/AppNav.vue';
import type { CallerCapabilities } from '@/api/types';
import type { NavView } from '@/utils/nav';

/**
 * Page frame: nav + content slot. Extracted so the nav (previously duplicated as a `row-actions`
 * button set in every view) renders consistently across pages. Each view renders its own
 * `StatusSummaryBar` (bound to its own data) inside the default slot, immediately below its
 * page header — `show-summary` is accepted for API symmetry with the plan but the actual bar
 * markup lives in the view itself since it needs per-entity counts/model.
 */
defineProps<{
  active: NavView;
  capabilities: CallerCapabilities;
  showSummary?: boolean;
  customLogoDataUri?: string | null;
}>();

const emit = defineEmits<{
  openCertificates: [];
  openAutomation: [];
  openAppRegistrations: [];
  openAppProxies: [];
  openSettings: [];
}>();
</script>

<template>
  <AppNav
    :active="active"
    :capabilities="capabilities"
    :custom-logo-data-uri="customLogoDataUri"
    @open-certificates="emit('openCertificates')"
    @open-automation="emit('openAutomation')"
    @open-app-registrations="emit('openAppRegistrations')"
    @open-app-proxies="emit('openAppProxies')"
    @open-settings="emit('openSettings')"
  />

  <slot />
</template>
