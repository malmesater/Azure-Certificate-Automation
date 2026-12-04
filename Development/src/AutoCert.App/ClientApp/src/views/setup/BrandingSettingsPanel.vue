<script setup lang="ts">
import { ref, watch } from 'vue';

import HelpTip from '@/components/HelpTip.vue';
import type { BrandingSettings } from '@/api/types';
import { useSettingsSave } from '@/composables/useSettingsSave';

// Kept comfortably under AppSettingsService.Branding.cs's MaxCustomLogoDataUriLength (32 KB of
// base64) so a rejected upload is caught here, client-side, rather than round-tripping to the API
// first — base64 inflates by ~4/3, so 24 KB of raw file bytes is the matching client-side cap.
const MAX_LOGO_FILE_BYTES = 24 * 1024;

const props = defineProps<{ branding: BrandingSettings }>();
const emit = defineEmits<{ saved: [message: string]; failed: [message: string] }>();

const { saving, save: saveSettings } = useSettingsSave(emit);

const customLogoDataUri = ref<string | null>(null);
const fileError = ref('');

watch(
  () => props.branding,
  (branding) => {
    customLogoDataUri.value = branding.customLogoDataUri;
  },
  { immediate: true },
);

function onFileSelected(event: Event) {
  fileError.value = '';

  const file = (event.target as HTMLInputElement).files?.[0];
  if (!file) {
    return;
  }

  if (file.size > MAX_LOGO_FILE_BYTES) {
    fileError.value = `"${file.name}" is ${Math.ceil(file.size / 1024)} KB — keep the logo under ${MAX_LOGO_FILE_BYTES / 1024} KB (an SVG works well at this size).`;
    (event.target as HTMLInputElement).value = '';
    return;
  }

  const reader = new FileReader();
  reader.onload = () => {
    customLogoDataUri.value = typeof reader.result === 'string' ? reader.result : null;
  };
  reader.onerror = () => {
    fileError.value = `Could not read "${file.name}".`;
  };
  reader.readAsDataURL(file);
}

function removeLogo() {
  customLogoDataUri.value = null;
  fileError.value = '';
}

function saveBranding() {
  return saveSettings({ branding: { customLogoDataUri: customLogoDataUri.value } }, 'Branding settings saved.');
}
</script>

<template>
  <form @submit.prevent="saveBranding">
    <div class="panel">
      <h2>Branding</h2>
      <div class="field">
        <label for="branding-custom-logo">Custom logo</label>
        <HelpTip>
          Shown in the top navigation bar, alongside AutoCert's own brand mark — lets this
          deployment carry your own logo. SVG or PNG, under {{ MAX_LOGO_FILE_BYTES / 1024 }} KB.
        </HelpTip>

        <div v-if="customLogoDataUri" style="display: flex; align-items: center; gap: 0.75rem; margin-bottom: 0.5rem">
          <img :src="customLogoDataUri" alt="Current custom logo" style="height: 32px; width: auto; border-radius: 6px" />
          <button type="button" class="secondary" @click="removeLogo">Remove</button>
        </div>

        <input id="branding-custom-logo" type="file" accept="image/svg+xml,image/png" @change="onFileSelected" />
        <p v-if="fileError" class="help" style="color: var(--danger)">{{ fileError }}</p>
      </div>
      <button type="submit" :disabled="saving">{{ saving ? 'Saving…' : 'Save' }}</button>
    </div>
  </form>
</template>
