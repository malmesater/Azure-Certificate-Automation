<script setup lang="ts">
import { computed, ref, watch } from 'vue';

import type { ProviderFieldValue, SettingsCatalog, ServiceDeskTargetSummary, WebhookEventName } from '@/api/types';
import ServiceDeskTargetDialog from '@/components/ServiceDeskTargetDialog.vue';
import SettingsCardList from '@/components/SettingsCardList.vue';
import type { SettingsCardItem } from '@/components/SettingsCardList.vue';
import { useNotificationTest } from '@/composables/useNotificationTest';
import { newEntryId, upsertById, useSettingsSave } from '@/composables/useSettingsSave';

const props = defineProps<{ targets: ServiceDeskTargetSummary[]; catalog: SettingsCatalog | null }>();
const emit = defineEmits<{ saved: [message: string]; failed: [message: string] }>();

const { saving, save } = useSettingsSave(emit);
const { testing, test } = useNotificationTest(emit, 'serviceDesk');

const targets = ref<ServiceDeskTargetSummary[]>([]);
const showDialog = ref(false);
const editing = ref<ServiceDeskTargetSummary | null>(null);

watch(() => props.targets, (value) => (targets.value = value), { immediate: true });

const items = computed<SettingsCardItem[]>(() =>
  targets.value.map((target) => ({
    key: target.id,
    name: target.label || target.displayName,
    subtext: `${target.baseUrl} · ${target.events.join(', ')}`,
  })),
);

function openDialog(id?: string) {
  editing.value = id ? (targets.value.find((target) => target.id === id) ?? null) : null;
  showDialog.value = true;
}

/**
 * Mirrors the backend's field-merging rules (blank secret keeps the existing value, blank
 * non-secret falls back to the catalog default) so the list reflects the save immediately, rather
 * than re-fetching from a server that has not restarted to pick it up yet.
 */
function buildTargetSummary(
  id: string,
  providerKey: string,
  baseUrl: string,
  label: string,
  events: WebhookEventName[],
  fields: Record<string, string>,
): ServiceDeskTargetSummary {
  const descriptor = props.catalog?.serviceDesks.find((candidate) => candidate.key === providerKey);
  const existing = targets.value.find((target) => target.id === id);
  const carriesExistingFields = existing?.providerKey === providerKey;

  return {
    id,
    providerKey,
    displayName: descriptor?.displayName ?? providerKey,
    baseUrl: baseUrl || existing?.baseUrl || '',
    label,
    events,
    fields: (descriptor?.fields ?? []).map((field): ProviderFieldValue => {
      const submitted = fields[field.name];

      if (submitted) {
        return { name: field.name, value: field.isSecret ? null : submitted, hasValue: true, isSecret: field.isSecret };
      }

      if (field.isSecret) {
        const existingField = carriesExistingFields ? existing?.fields.find((candidate) => candidate.name === field.name) : undefined;

        return { name: field.name, value: null, hasValue: existingField?.hasValue ?? false, isSecret: true };
      }

      return { name: field.name, value: field.defaultValue ?? null, hasValue: !!field.defaultValue, isSecret: false };
    }),
  };
}

async function handleSubmit(payload: {
  id: string | null;
  providerKey: string;
  baseUrl: string;
  label: string;
  events: WebhookEventName[];
  fields: Record<string, string>;
}) {
  const id = newEntryId(payload.id);

  const ok = await save({ serviceDeskTargetUpsert: { ...payload, id } }, 'Service desk saved.', 'Save failed.', () => {
    targets.value = upsertById(
      targets.value,
      buildTargetSummary(id, payload.providerKey, payload.baseUrl, payload.label, payload.events, payload.fields),
    );
  });

  if (ok) {
    showDialog.value = false;
  }
}

function handleRemove(id: string) {
  const target = targets.value.find((candidate) => candidate.id === id);

  if (!target || !confirm(`Remove the service desk "${target.label || target.displayName}"? Its credentials are deleted with it.`)) {
    return;
  }

  return save(
    { serviceDeskTargetRemove: target.id },
    'Service desk removed.',
    'Failed to remove the service desk.',
    () => {
      targets.value = targets.value.filter((candidate) => candidate.id !== target.id);
    },
  );
}
</script>

<template>
  <SettingsCardList
    title="Service desk tickets"
    add-label="Add service desk"
    empty-text='No service desks configured yet. Click "Add service desk" to configure the first one.'
    :items="items"
    :busy="saving || testing"
    testable
    @test="test"
    @add="openDialog()"
    @edit="openDialog"
    @remove="handleRemove"
  >
    <template #help>
      Opens a ticket when a certificate is issued/renewed or fails, when an automation fails to update
      a certificate on its target, when Entra ID credentials are rotated, or when a newer AutoCert
      version is released — alongside any webhook or e-mail notification. Configure several service
      desks to route different events to different destinations, each with its own credentials.
      "Send test" creates a real ticket (and closes it again where the service desk allows) so you can
      see that the connection works; it tests the configuration the app is running with, so restart
      the app after saving first.
    </template>
  </SettingsCardList>

  <ServiceDeskTargetDialog
    v-if="showDialog"
    :catalog="catalog?.serviceDesks ?? []"
    :editing="editing"
    @submit="handleSubmit"
    @cancel="showDialog = false"
  />
</template>
