<script setup lang="ts">
import { computed, ref, watch } from 'vue';

import type { EmailRecipientGroupSummary, WebhookEventName } from '@/api/types';
import EmailRecipientGroupDialog from '@/components/EmailRecipientGroupDialog.vue';
import SettingsCardList from '@/components/SettingsCardList.vue';
import type { SettingsCardItem } from '@/components/SettingsCardList.vue';
import { useNotificationTest } from '@/composables/useNotificationTest';
import { newEntryId, upsertById, useSettingsSave } from '@/composables/useSettingsSave';

const props = defineProps<{ groups: EmailRecipientGroupSummary[] }>();
const emit = defineEmits<{ saved: [message: string]; failed: [message: string]; changed: [groups: EmailRecipientGroupSummary[]] }>();

const { saving, save } = useSettingsSave(emit);
const { testing, test } = useNotificationTest(emit, 'email');

const groups = ref<EmailRecipientGroupSummary[]>([]);
const showDialog = ref(false);
const editing = ref<EmailRecipientGroupSummary | null>(null);

watch(() => props.groups, (value) => (groups.value = value), { immediate: true });

const items = computed<SettingsCardItem[]>(() =>
  groups.value.map((group) => ({
    key: group.id,
    name: group.label || group.recipients.join(', '),
    subtext: `${group.recipients.join(', ')} · ${group.events.join(', ')}`,
  })),
);

function openDialog(id?: string) {
  editing.value = id ? (groups.value.find((group) => group.id === id) ?? null) : null;
  showDialog.value = true;
}

async function handleSubmit(payload: { id: string | null; label: string; recipients: string[]; events: WebhookEventName[] }) {
  const id = newEntryId(payload.id);

  const ok = await save({ emailRecipientGroupUpsert: { ...payload, id } }, 'Recipient group saved.', 'Save failed.', () => {
    groups.value = upsertById(groups.value, { id, label: payload.label, recipients: payload.recipients, events: payload.events });
  });

  if (ok) {
    showDialog.value = false;
  }
}

function handleRemove(id: string) {
  const group = groups.value.find((candidate) => candidate.id === id);

  if (!group || !confirm(`Remove the recipient group "${group.label || group.recipients.join(', ')}"?`)) {
    return;
  }

  return save(
    { emailRecipientGroupRemove: group.id },
    'Recipient group removed.',
    'Failed to remove the recipient group.',
    () => {
      groups.value = groups.value.filter((candidate) => candidate.id !== group.id);
    },
  );
}

// The e-mail channel panel refuses to enable a provider with no recipient groups, so it needs to
// see this list change without a reload.
watch(groups, (value) => emit('changed', value), { deep: true });
</script>

<template>
  <SettingsCardList
    title="Email recipient groups"
    add-label="Add group"
    empty-text='No recipient groups configured yet. Click "Add group" to configure the first one.'
    :items="items"
    :busy="saving || testing"
    testable
    @test="test"
    @add="openDialog()"
    @edit="openDialog"
    @remove="handleRemove"
  >
    <template #help>
      Each group has its own recipient list and event subset, all sent through the shared e-mail channel above —
      e.g. failures to one distribution list, everything else to another.
    </template>
  </SettingsCardList>

  <EmailRecipientGroupDialog
    v-if="showDialog"
    :editing="editing"
    @submit="handleSubmit"
    @cancel="showDialog = false"
  />
</template>
