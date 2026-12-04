<script setup lang="ts">
import { ShieldCheck } from 'lucide-vue-next';

import type { CallerCapabilities } from '@/api/types';
import type { NavView } from '@/utils/nav';

/** Extracted top nav, shared by every view via `AppShell` (replaces the duplicated `row-actions`
 * button set previously repeated in each view's own `<template>`). Each link is gated on the
 * matching capability from `GET /api/me` — a role's holder only ever sees the sections it grants,
 * rather than every section with a 403 waiting behind the ones it doesn't. */
defineProps<{
  active: NavView;
  capabilities: CallerCapabilities;
  /** Customer-uploaded logo (Settings → Branding), rendered opposite the product brand mark —
   * "whose deployment this is," distinct from AppFooter's "who operates this bot" attribution.
   * Null/unset renders nothing extra here. */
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
  <nav class="app-nav">
    <div class="app-nav__inner">
      <span class="app-nav__brand">
        <ShieldCheck :size="18" aria-hidden="true" />
        AutoCert
      </span>
      <div class="app-nav__right">
        <div class="app-nav__links">
          <button
            v-if="capabilities.canReadCertificates"
            type="button"
            class="app-nav__link"
            :class="{ 'is-active': active === 'certificates' }"
            @click="emit('openCertificates')"
          >
            Certificates
          </button>
          <button
            v-if="capabilities.canReadDistributionTargets"
            type="button"
            class="app-nav__link"
            :class="{ 'is-active': active === 'automation' }"
            @click="emit('openAutomation')"
          >
            Automation
          </button>
          <button
            v-if="capabilities.canReadEntraDirectory"
            type="button"
            class="app-nav__link"
            :class="{ 'is-active': active === 'app-registrations' }"
            @click="emit('openAppRegistrations')"
          >
            Entra ID Applications
          </button>
          <button
            v-if="capabilities.canReadEntraDirectory"
            type="button"
            class="app-nav__link"
            :class="{ 'is-active': active === 'app-proxies' }"
            @click="emit('openAppProxies')"
          >
            App Proxies
          </button>
          <button
            v-if="capabilities.canReadSettings"
            type="button"
            class="app-nav__link"
            :class="{ 'is-active': active === 'setup' }"
            @click="emit('openSettings')"
          >
            Settings
          </button>
        </div>

        <img v-if="customLogoDataUri" :src="customLogoDataUri" alt="Customer logo" class="app-nav__custom-logo" />
      </div>
    </div>
  </nav>
</template>
