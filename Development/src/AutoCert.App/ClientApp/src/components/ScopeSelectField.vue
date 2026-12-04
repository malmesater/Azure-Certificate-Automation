<script lang="ts">
import { getMe } from '@/api/client';

// Module scope, so every dialog on the page shares one GET /api/me for the scope list. Scope
// groups only change from the Settings page, and a reload picks those changes up.
let assignableScopesPromise: Promise<string[]> | null = null;

function loadAssignableScopes(): Promise<string[]> {
  assignableScopesPromise ??= getMe()
    .then((capabilities) => capabilities.assignableScopes ?? [])
    .catch((error: unknown) => {
      assignableScopesPromise = null;
      throw error;
    });
  return assignableScopesPromise;
}
</script>

<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';

import HelpTip from '@/components/HelpTip.vue';

/**
 * Scope picker shared by the automation and Entra credential target dialogs. Offers exactly the
 * scopes the caller may assign (`assignableScopes` from GET /api/me), which is also all the API
 * accepts, so there is nothing to type and nothing to mistype. With no scopes available the field
 * stays disabled on "No scopes available" rather than falling back to free text.
 */
const model = defineModel<string>({ required: true });

const props = defineProps<{
  id: string;
  /** What gets restricted, for the help text — e.g. "automation" or "credential target". */
  subject: string;
}>();

const scopes = ref<string[]>([]);
const loading = ref(true);
const loadFailed = ref(false);

onMounted(async () => {
  try {
    scopes.value = await loadAssignableScopes();
  } catch {
    loadFailed.value = true;
  } finally {
    loading.value = false;
  }
});

/** An existing target can carry a scope the caller can no longer pick (e.g. its scope group was removed) — keep it visible instead of silently blanking it. */
const currentOutsideList = computed(() => (model.value && !scopes.value.includes(model.value) ? model.value : ''));

const noScopes = computed(() => !loading.value && scopes.value.length === 0 && !currentOutsideList.value);
</script>

<template>
  <div class="field">
    <label :for="id">Scope (optional)</label>
    <select :id="id" v-model="model" :disabled="loading || noScopes">
      <option v-if="loading" value="">Loading scopes…</option>
      <option v-else-if="noScopes" value="">{{ loadFailed ? "Couldn't load scopes" : 'No scopes available' }}</option>
      <template v-else>
        <option value="">None (visible to everyone with the relevant role)</option>
        <option v-if="currentOutsideList" :value="currentOutsideList">{{ currentOutsideList }} (current)</option>
        <option v-for="scope in scopes" :key="scope" :value="scope">{{ scope }}</option>
      </template>
    </select>
    <p v-if="noScopes && !loadFailed" class="help">
      Scopes come from the scope groups in Settings &gt; Access Control that you're a member of. None
      apply to you, so this {{ props.subject }} stays visible to everyone with the relevant role.
    </p>
    <HelpTip v-else>
      Restricts who can see/manage this {{ props.subject }} to members of the chosen scope's groups
      (Settings &gt; Access Control). Choose "None" to keep it visible to everyone with the relevant role.
    </HelpTip>
  </div>
</template>
