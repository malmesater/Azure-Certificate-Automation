<script setup lang="ts">
import { computed, ref, watch } from 'vue';

import type { ConfiguredDnsProvider, SettingsCatalog } from '@/api/types';
import DnsProviderDialog from '@/components/DnsProviderDialog.vue';
import SettingsCardList from '@/components/SettingsCardList.vue';
import type { SettingsCardItem } from '@/components/SettingsCardList.vue';
import { useSettingsSave } from '@/composables/useSettingsSave';

const props = defineProps<{ configured: ConfiguredDnsProvider[]; catalog: SettingsCatalog | null }>();
const emit = defineEmits<{ saved: [message: string]; failed: [message: string] }>();

const { saving, save } = useSettingsSave(emit);

const providers = ref<ConfiguredDnsProvider[]>([]);
const showDialog = ref(false);
const editing = ref<ConfiguredDnsProvider | null>(null);

watch(() => props.configured, (configured) => (providers.value = configured), { immediate: true });

/** The non-secret field values, as a one-line "what is this pointed at" summary. */
function summarize(provider: ConfiguredDnsProvider): string {
  return (
    provider.fields
      .filter((field) => !field.isSecret && field.value)
      .map((field) => field.value)
      .join(' · ') || 'No additional configuration'
  );
}

const items = computed<SettingsCardItem[]>(() =>
  providers.value.map((provider) => ({ key: provider.key, name: provider.displayName, subtext: summarize(provider) })),
);

function openDialog(key?: string) {
  editing.value = key ? (providers.value.find((provider) => provider.key === key) ?? null) : null;
  showDialog.value = true;
}

/**
 * Mirrors the backend's field-merging rules (AppSettingsService's blank-secret-means-keep-existing
 * convention) so the provider list can be updated locally right after a save instead of re-fetching
 * from a server that hasn't restarted to pick it up yet.
 */
function buildConfiguredProvider(key: string, fields: Record<string, string>): ConfiguredDnsProvider {
  const descriptor = props.catalog?.dnsProviders.find((candidate) => candidate.key === key);
  const existing = providers.value.find((provider) => provider.key === key);

  return {
    key,
    displayName: descriptor?.displayName ?? key,
    fields: (descriptor?.fields ?? []).map((field) => {
      const submitted = fields[field.name];

      if (submitted) {
        return { name: field.name, value: submitted, hasValue: true, isSecret: field.isSecret };
      }

      if (field.isSecret) {
        const existingField = existing?.fields.find((candidate) => candidate.name === field.name);
        return { name: field.name, value: existingField?.value ?? null, hasValue: existingField?.hasValue ?? false, isSecret: true };
      }

      return { name: field.name, value: field.defaultValue ?? null, hasValue: !!field.defaultValue, isSecret: false };
    }),
  };
}

async function handleSubmit(key: string, fields: Record<string, string>) {
  const ok = await save({ dnsProviderType: key, dnsProviderFields: fields }, 'DNS provider saved.', 'Save failed.', () => {
    const saved = buildConfiguredProvider(key, fields);
    const index = providers.value.findIndex((provider) => provider.key === key);

    providers.value = index >= 0
      ? providers.value.map((provider, i) => (i === index ? saved : provider))
      : [...providers.value, saved];
  });

  if (ok) {
    showDialog.value = false;
  }
}

function handleRemove(key: string) {
  const provider = providers.value.find((candidate) => candidate.key === key);

  if (!provider || !confirm(`Remove the "${provider.displayName}" DNS provider? Certificates that use it will no longer be able to renew.`)) {
    return;
  }

  return save(
    { dnsProviderRemove: provider.key },
    `"${provider.displayName}" removed.`,
    'Failed to remove the DNS provider.',
    () => {
      providers.value = providers.value.filter((candidate) => candidate.key !== provider.key);
    },
  );
}
</script>

<template>
  <SettingsCardList
    title="DNS providers"
    add-label="Add provider"
    empty-text='No DNS providers configured yet. Click "Add provider" to configure the first one.'
    :items="items"
    :busy="saving"
    @add="openDialog()"
    @edit="openDialog"
    @remove="handleRemove"
  >
    <template #help>
      Each certificate picks its DNS provider individually when issued — configure as many providers as the
      domains you manage need, and keep them all active side by side.
    </template>
  </SettingsCardList>

  <DnsProviderDialog
    v-if="showDialog"
    :catalog="catalog?.dnsProviders ?? []"
    :configured-keys="providers.map((provider) => provider.key)"
    :editing="editing"
    @submit="handleSubmit"
    @cancel="showDialog = false"
  />
</template>
