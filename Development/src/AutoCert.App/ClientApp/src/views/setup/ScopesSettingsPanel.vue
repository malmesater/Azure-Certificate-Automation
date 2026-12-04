<script setup lang="ts">
import { computed, ref, watch } from 'vue';

import type { ScopeGroupSummary } from '@/api/types';
import ScopeGroupDialog from '@/components/ScopeGroupDialog.vue';
import SettingsCardList from '@/components/SettingsCardList.vue';
import type { SettingsCardItem } from '@/components/SettingsCardList.vue';
import { newEntryId, upsertById, useSettingsSave } from '@/composables/useSettingsSave';

const props = defineProps<{ scopeGroups: ScopeGroupSummary[] }>();
const emit = defineEmits<{ saved: [message: string]; failed: [message: string] }>();

const { saving, save } = useSettingsSave(emit);

const scopeGroups = ref<ScopeGroupSummary[]>([]);
const showDialog = ref(false);
const editing = ref<ScopeGroupSummary | null>(null);

watch(() => props.scopeGroups, (value) => (scopeGroups.value = value), { immediate: true });

const items = computed<SettingsCardItem[]>(() =>
  scopeGroups.value.map((group) => ({
    key: group.id,
    name: group.displayName || group.scopeName,
    subtext: `Scope "${group.scopeName}" · group ${group.entraGroupObjectId}`,
  })),
);

function openDialog(id?: string) {
  editing.value = id ? (scopeGroups.value.find((group) => group.id === id) ?? null) : null;
  showDialog.value = true;
}

async function handleSubmit(payload: { id: string | null; scopeName: string; entraGroupObjectId: string; displayName: string }) {
  const id = newEntryId(payload.id);

  const ok = await save({ scopeGroupUpsert: { ...payload, id } }, 'Scope group saved.', 'Save failed.', () => {
    scopeGroups.value = upsertById(scopeGroups.value, {
      id,
      scopeName: payload.scopeName,
      entraGroupObjectId: payload.entraGroupObjectId,
      displayName: payload.displayName || null,
    });
  });

  if (ok) {
    showDialog.value = false;
  }
}

function handleRemove(id: string) {
  const group = scopeGroups.value.find((candidate) => candidate.id === id);

  if (!group || !confirm(`Remove the scope group "${group.displayName || group.scopeName}"? Any target still tagged with this scope becomes invisible to members of this group until re-tagged or the mapping is re-added.`)) {
    return;
  }

  return save(
    { scopeGroupRemove: group.id },
    'Scope group removed.',
    'Failed to remove the scope group.',
    () => {
      scopeGroups.value = scopeGroups.value.filter((candidate) => candidate.id !== group.id);
    },
  );
}
</script>

<template>
  <SettingsCardList
    title="Scope groups"
    add-label="Add scope group"
    empty-text='No scope groups configured yet. Distribution targets and Entra credential targets are visible to any role-holder until at least one is added.'
    :items="items"
    :busy="saving"
    @add="openDialog()"
    @edit="openDialog"
    @remove="handleRemove"
  >
    <template #help>
      Maps an Entra ID security group to a short scope name. Anyone tagging a distribution target or
      Entra credential target with that scope name restricts it to members of the mapped group (plus
      anyone holding the relevant role with no scope of their own is unaffected — untagged resources
      stay visible to everyone). Requires the app registration's <code>groupMembershipClaims</code>
      setting, already configured by <code>Deployment/Pre-install.ps1</code>.
    </template>
  </SettingsCardList>

  <ScopeGroupDialog
    v-if="showDialog"
    :editing="editing"
    @submit="handleSubmit"
    @cancel="showDialog = false"
  />
</template>
