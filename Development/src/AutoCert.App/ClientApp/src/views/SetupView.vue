<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { Bell, Globe, ImageIcon, KeyRound, Shield } from 'lucide-vue-next';

import { ApiError, getSettings, updateSettings } from '@/api/client';
import type { GetSettingsResponse } from '@/api/types';
import SettingsCategoryNav from '@/components/SettingsCategoryNav.vue';
import type { SettingsCategory } from '@/components/SettingsCategoryNav.vue';
import AcmeSettingsPanel from '@/views/setup/AcmeSettingsPanel.vue';
import BrandingSettingsPanel from '@/views/setup/BrandingSettingsPanel.vue';
import DnsProviderSettingsPanel from '@/views/setup/DnsProviderSettingsPanel.vue';
import NotificationSettingsPanel from '@/views/setup/NotificationSettingsPanel.vue';
import ScopesSettingsPanel from '@/views/setup/ScopesSettingsPanel.vue';

const props = defineProps<{ canCancel: boolean }>();
const emit = defineEmits<{ saved: []; cancel: [] }>();

const loading = ref(true);
const errorMessage = ref('');
const successMessage = ref('');

// Saving a section never restarts the app on its own (each restart takes the app down for a bit) —
// it just marks a restart as owed. Nothing takes effect until "Restart service" below is clicked,
// so several sections can be filled in first and applied with a single restart.
const restartPending = ref(false);
const restarting = ref(false);

const settings = ref<GetSettingsResponse | null>(null);

type CategoryId = 'acme' | 'dns' | 'notifications' | 'branding' | 'access';
const category = ref<CategoryId>('acme');
const categories: SettingsCategory[] = [
  { id: 'acme', label: 'ACME Client', description: 'Certificate authority & account', icon: KeyRound },
  { id: 'dns', label: 'DNS Providers', description: 'Where challenge records get created', icon: Globe },
  { id: 'notifications', label: 'Notifications', description: 'Webhook, service desk & e-mail', icon: Bell },
  { id: 'branding', label: 'Branding', description: 'Custom logo for this deployment', icon: ImageIcon },
  { id: 'access', label: 'Access Control', description: 'Scope groups for delegated RBAC', icon: Shield },
];

function onPanelSaved(message: string) {
  errorMessage.value = '';
  successMessage.value = message;
  restartPending.value = true;
}

function onPanelFailed(message: string) {
  successMessage.value = '';
  errorMessage.value = message;
}

async function load() {
  loading.value = true;
  errorMessage.value = '';

  try {
    settings.value = await getSettings();
  } catch (err) {
    errorMessage.value = err instanceof Error ? err.message : 'Could not load current settings.';
  } finally {
    loading.value = false;
  }
}

/** Polls the API back to life after a restart, rather than reloading into a site that is still down. */
async function waitForRestart() {
  // Give the site a moment to actually go down before probing it again.
  await new Promise((resolve) => setTimeout(resolve, 4000));

  for (let attempt = 0; attempt < 10; attempt++) {
    try {
      await getSettings();
      return;
    } catch {
      await new Promise((resolve) => setTimeout(resolve, 2000));
    }
  }
}

async function restartNow() {
  restarting.value = true;
  errorMessage.value = '';
  successMessage.value = '';

  try {
    await updateSettings({ restartService: true });
    successMessage.value = 'Restarting the app to apply your changes…';
    await waitForRestart();
    await load();
    restartPending.value = false;
    emit('saved');
  } catch (err) {
    errorMessage.value = err instanceof ApiError ? err.message : 'Restart failed.';
  } finally {
    restarting.value = false;
  }
}

onMounted(load);
</script>

<template>
  <div class="page">
    <div class="page-header">
      <div>
        <h1>AutoCert setup</h1>
        <p class="subtitle">Configure the ACME account, DNS providers, and notifications used by AutoCert.</p>
      </div>
      <button v-if="props.canCancel" class="secondary" @click="emit('cancel')">Back to certificates</button>
    </div>

    <div v-if="errorMessage" class="status error">{{ errorMessage }}</div>
    <div v-if="successMessage" class="status success">{{ successMessage }}</div>

    <div v-if="restartPending" class="status restart-banner">
      <span>You have unrestarted changes — they won't take effect until the service restarts. Feel free to keep making more changes first.</span>
      <button type="button" :disabled="restarting" @click="restartNow">{{ restarting ? 'Restarting…' : 'Restart service now' }}</button>
    </div>

    <div v-if="!loading && settings" class="settings-shell">
      <SettingsCategoryNav :categories="categories" :active="category" @select="category = ($event as CategoryId)" />

      <div class="settings-content">
        <AcmeSettingsPanel
          v-if="category === 'acme'"
          :acme="settings.current.acme"
          @saved="onPanelSaved"
          @failed="onPanelFailed"
        />

        <DnsProviderSettingsPanel
          v-else-if="category === 'dns'"
          :configured="settings.current.configuredDnsProviders"
          :catalog="settings.catalog"
          @saved="onPanelSaved"
          @failed="onPanelFailed"
        />

        <NotificationSettingsPanel
          v-else-if="category === 'notifications'"
          :current="settings.current"
          :catalog="settings.catalog"
          @saved="onPanelSaved"
          @failed="onPanelFailed"
        />

        <BrandingSettingsPanel
          v-else-if="category === 'branding'"
          :branding="settings.current.branding"
          @saved="onPanelSaved"
          @failed="onPanelFailed"
        />

        <ScopesSettingsPanel
          v-else-if="category === 'access'"
          :scope-groups="settings.current.scopeGroups"
          @saved="onPanelSaved"
          @failed="onPanelFailed"
        />
      </div>
    </div>
  </div>
</template>
