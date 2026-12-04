<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';

import { getMe, getSettings, getVersion } from '@/api/client';
import type { CallerCapabilities, VersionInfo } from '@/api/types';
import type { NavView } from '@/utils/nav';

import AppFooter from '@/components/AppFooter.vue';
import AppShell from '@/components/AppShell.vue';
import AppRegistrationsView from '@/views/AppRegistrationsView.vue';
import AppProxyApplicationsView from '@/views/AppProxyApplicationsView.vue';
import AutomationView from '@/views/AutomationView.vue';
import CertificatesView from '@/views/CertificatesView.vue';
import SetupView from '@/views/SetupView.vue';

type View = 'loading' | 'no-access' | NavView;

const view = ref<View>('loading');
const hasConfiguredProvider = ref(false);
const version = ref('');
// From GET /api/version: also says whether a newer release is published. Loaded alongside the
// rest, never blocking the first view — the footer simply fills in when it arrives.
const versionInfo = ref<VersionInfo | null>(null);
const customLogoDataUri = ref<string | null>(null);
// Non-null once GET /api/me succeeds — every one of the 5 nav buttons and the initial landing
// view are gated on this, so a caller only ever sees the sections their roles actually grant.
const capabilities = ref<CallerCapabilities | null>(null);

/** First section (in nav order) the caller's capabilities allow them to read. `null` means an
 * authenticated caller somehow holds none of the 5 roles — shouldn't happen given
 * appRoleAssignmentRequired, but rendering nothing is better than guessing a view they can't see. */
function firstVisibleView(caps: CallerCapabilities): NavView | null {
  if (caps.canReadCertificates) return 'certificates';
  if (caps.canReadDistributionTargets) return 'automation';
  if (caps.canReadEntraDirectory) return 'app-registrations';
  if (caps.canReadSettings) return 'setup';
  return null;
}

async function determineInitialView() {
  try {
    capabilities.value = await getMe();
  } catch {
    // Not authenticated (client.ts already redirects to sign-in on the 401 above) or the app is
    // still starting up — nothing to show until that resolves.
    view.value = 'no-access';
    return;
  }

  const caps = capabilities.value;

  void loadVersionInfo();

  if (caps.canReadSettings) {
    try {
      const data = await getSettings();
      hasConfiguredProvider.value = data.current.configuredDnsProviders.length > 0;
      version.value = data.current.version;
      customLogoDataUri.value = data.current.branding.customLogoDataUri;
    } catch {
      // Capability said yes but the call still failed (transient) — fall through to the
      // capability-only landing-view logic below rather than blocking on it.
    }

    if (!hasConfiguredProvider.value) {
      view.value = 'setup';
      return;
    }
  }

  view.value = firstVisibleView(caps) ?? 'no-access';
}

async function loadVersionInfo() {
  try {
    versionInfo.value = await getVersion();
    version.value = versionInfo.value.current;
  } catch {
    // Older backend or a transient failure — the footer falls back to the settings version.
  }
}

function handleSaved() {
  hasConfiguredProvider.value = true;
  view.value = 'certificates';
}

function handleCancelSetup() {
  view.value = 'certificates';
}

function openSettings() {
  view.value = 'setup';
}

function openAutomation() {
  view.value = 'automation';
}

function openCertificates() {
  view.value = 'certificates';
}

function openAppRegistrations() {
  view.value = 'app-registrations';
}

function openAppProxies() {
  view.value = 'app-proxies';
}

// Narrows `view` (which also carries the 'loading'/'no-access' states) down to a real NavView for
// AppShell's `active` prop — kept as its own computed rather than inline in the template so the
// v-if below narrows cleanly for both this and the capabilities null-check together.
const activeNavView = computed<NavView | null>(() => (view.value === 'loading' || view.value === 'no-access' ? null : view.value));

onMounted(determineInitialView);
</script>

<template>
  <AppShell
    v-if="activeNavView && capabilities"
    :active="activeNavView"
    :capabilities="capabilities"
    :show-summary="view !== 'setup'"
    :custom-logo-data-uri="customLogoDataUri"
    @open-certificates="openCertificates"
    @open-automation="openAutomation"
    @open-app-registrations="openAppRegistrations"
    @open-app-proxies="openAppProxies"
    @open-settings="openSettings"
  >
    <SetupView v-if="view === 'setup'" :can-cancel="hasConfiguredProvider" @saved="handleSaved" @cancel="handleCancelSetup" />
    <CertificatesView v-else-if="view === 'certificates'" :capabilities="capabilities" />
    <AutomationView v-else-if="view === 'automation'" />
    <AppRegistrationsView v-else-if="view === 'app-registrations'" />
    <AppProxyApplicationsView v-else-if="view === 'app-proxies'" />
  </AppShell>

  <div v-else-if="view === 'no-access'" class="no-access">
    <p>Your account is signed in but isn't assigned any role in this application yet. Contact your administrator to be assigned one.</p>
  </div>

  <AppFooter :version="version" :latest-version="versionInfo?.updateAvailable ? versionInfo.latest : null" :release-url="versionInfo?.releaseUrl ?? null" />
</template>

<style scoped>
.no-access {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 60vh;
  padding: 2rem;
  text-align: center;
  color: var(--muted);
}
</style>
