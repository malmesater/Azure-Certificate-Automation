<script setup lang="ts">
import { computed, ref, watch } from 'vue';

import type { WebhookEventName, WebhookPayloadType, WebhookTargetSummary } from '@/api/types';
import SettingsCardList from '@/components/SettingsCardList.vue';
import type { SettingsCardItem } from '@/components/SettingsCardList.vue';
import WebhookTargetDialog from '@/components/WebhookTargetDialog.vue';
import { newEntryId, upsertById, useSettingsSave } from '@/composables/useSettingsSave';

const props = defineProps<{ targets: WebhookTargetSummary[] }>();
const emit = defineEmits<{ saved: [message: string]; failed: [message: string] }>();

const { saving, save } = useSettingsSave(emit);

const targets = ref<WebhookTargetSummary[]>([]);
const showDialog = ref(false);
const editing = ref<WebhookTargetSummary | null>(null);

watch(() => props.targets, (value) => (targets.value = value), { immediate: true });

const items = computed<SettingsCardItem[]>(() =>
  targets.value.map((target) => ({
    key: target.id,
    name: target.label || 'Webhook target',
    subtext: `${target.payloadType} · ${target.events.join(', ')}`,
  })),
);

function openDialog(id?: string) {
  editing.value = id ? (targets.value.find((target) => target.id === id) ?? null) : null;
  showDialog.value = true;
}

async function handleSubmit(payload: {
  id: string | null;
  endpoint: string;
  label: string;
  events: WebhookEventName[];
  payloadType: WebhookPayloadType;
}) {
  const id = newEntryId(payload.id);

  const ok = await save({ webhookTargetUpsert: { ...payload, id } }, 'Webhook target saved.', 'Save failed.', () => {
    targets.value = upsertById(targets.value, {
      id,
      label: payload.label,
      events: payload.events,
      payloadType: payload.payloadType,
    });
  });

  if (ok) {
    showDialog.value = false;
  }
}

function handleRemove(id: string) {
  const target = targets.value.find((candidate) => candidate.id === id);

  if (!target || !confirm(`Remove the webhook target "${target.label || target.id}"?`)) {
    return;
  }

  return save(
    { webhookTargetRemove: target.id },
    'Webhook target removed.',
    'Failed to remove the webhook target.',
    () => {
      targets.value = targets.value.filter((candidate) => candidate.id !== target.id);
    },
  );
}
</script>

<template>
  <SettingsCardList
    title="Webhook targets"
    add-label="Add target"
    empty-text='No webhook targets configured yet. Click "Add target" to configure the first one.'
    :items="items"
    :busy="saving"
    @add="openDialog()"
    @edit="openDialog"
    @remove="handleRemove"
  >
    <template #help>
      Posts a message to Slack, Microsoft Teams, or any HTTP endpoint when certificates are
      issued/renewed/distributed, when Entra ID credentials are rotated, or when a newer
      AutoCert version is released. Configure several targets to route different
      events to different destinations — e.g. failures to one Teams channel, everything else
      to another.
    </template>
  </SettingsCardList>

  <WebhookTargetDialog
    v-if="showDialog"
    :editing="editing"
    @submit="handleSubmit"
    @cancel="showDialog = false"
  />
</template>
