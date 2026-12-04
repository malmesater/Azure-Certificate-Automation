<script setup lang="ts">
import { ref } from 'vue';

import HelpTip from '@/components/HelpTip.vue';
import type { ScopeGroupSummary } from '@/api/types';

const props = defineProps<{
  editing?: ScopeGroupSummary | null;
}>();

const emit = defineEmits<{
  submit: [payload: { id: string | null; scopeName: string; entraGroupObjectId: string; displayName: string }];
  cancel: [];
}>();

const scopeName = ref(props.editing?.scopeName ?? '');
const entraGroupObjectId = ref(props.editing?.entraGroupObjectId ?? '');
const displayName = ref(props.editing?.displayName ?? '');
const errorMessage = ref('');

const scopeNamePattern = /^[A-Za-z0-9][A-Za-z0-9-]{0,63}$/;
const guidPattern = /^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$/;

function submit() {
  errorMessage.value = '';

  if (!scopeNamePattern.test(scopeName.value.trim())) {
    errorMessage.value = 'Scope name must be 1-64 characters and contain only letters, numbers, and hyphens.';
    return;
  }

  if (!guidPattern.test(entraGroupObjectId.value.trim())) {
    errorMessage.value = 'Entra group object ID must be a GUID — copy it from the group\'s Overview page in the Entra admin center.';
    return;
  }

  emit('submit', {
    id: props.editing?.id ?? null,
    scopeName: scopeName.value.trim(),
    entraGroupObjectId: entraGroupObjectId.value.trim(),
    displayName: displayName.value.trim(),
  });
}
</script>

<template>
  <div class="modal-backdrop" @click.self="emit('cancel')">
    <div class="modal">
      <h2>{{ editing ? 'Edit scope group' : 'Add scope group' }}</h2>

      <div v-if="errorMessage" class="status error">{{ errorMessage }}</div>

      <div class="field">
        <label for="scope-group-name">Scope name</label>
        <input id="scope-group-name" type="text" v-model="scopeName" placeholder="e.g. contoso" />
        <HelpTip>Shown as the scope option when tagging distribution targets and Entra credential targets. Several groups can share the same scope name.</HelpTip>
      </div>

      <div class="field">
        <label for="scope-group-object-id">Entra security group object ID</label>
        <input id="scope-group-object-id" type="text" v-model="entraGroupObjectId" placeholder="11111111-2222-3333-4444-555555555555" />
        <HelpTip>The group's Object ID from the Entra admin center — Groups → this group → Overview. Membership in this group is what grants the scope.</HelpTip>
      </div>

      <div class="field">
        <label for="scope-group-display-name">Display name (optional)</label>
        <input id="scope-group-display-name" type="text" v-model="displayName" placeholder="e.g. Contoso Operators" />
        <HelpTip>Cached label only, so this list doesn't need a live Graph lookup to be readable.</HelpTip>
      </div>

      <div class="modal-actions">
        <button type="button" class="secondary" @click="emit('cancel')">Cancel</button>
        <button type="button" @click="submit">{{ editing ? 'Save changes' : 'Add scope group' }}</button>
      </div>
    </div>
  </div>
</template>
