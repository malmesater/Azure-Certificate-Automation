<script setup lang="ts">
import { computed, ref, watch } from 'vue';

import HelpTip from '@/components/HelpTip.vue';
import type { ConfiguredDnsProvider, DnsProviderDescriptor, DnsProviderFieldValue } from '@/api/types';

import DnsZoneListField from '@/components/DnsZoneListField.vue';

const props = defineProps<{
  catalog: DnsProviderDescriptor[];
  /** Keys of already-configured providers — excluded from the picker unless this is an edit. */
  configuredKeys: string[];
  editing?: ConfiguredDnsProvider | null;
}>();

const emit = defineEmits<{
  submit: [key: string, fields: Record<string, string>];
  cancel: [];
}>();

const availableProviders = computed(() =>
  props.editing ? props.catalog : props.catalog.filter((provider) => !props.configuredKeys.includes(provider.key)),
);

const selectedKey = ref(props.editing?.key ?? availableProviders.value[0]?.key ?? '');
const fieldValues = ref<Record<string, string>>({});
const errorMessage = ref('');

const selectedDescriptor = computed(() => props.catalog.find((provider) => provider.key === selectedKey.value));

function existingFieldValue(name: string): DnsProviderFieldValue | undefined {
  return props.editing?.fields.find((field) => field.name === name);
}

function resetFieldValues() {
  const values: Record<string, string> = {};

  selectedDescriptor.value?.fields.forEach((field) => {
    const existing = existingFieldValue(field.name);
    values[field.name] = field.isSecret ? '' : (existing?.value ?? field.defaultValue ?? '');
  });

  fieldValues.value = values;
}

watch(selectedKey, resetFieldValues, { immediate: true });

function fieldPlaceholder(field: { name: string; isSecret: boolean; defaultValue?: string | null }): string {
  if (!field.isSecret) {
    return '';
  }

  return existingFieldValue(field.name)?.hasValue ? '•••••••• (unchanged if left blank)' : field.defaultValue || '';
}

function submit() {
  errorMessage.value = '';

  if (!selectedKey.value) {
    errorMessage.value = 'Select a DNS provider.';
    return;
  }

  const missingRequired = (selectedDescriptor.value?.fields ?? []).filter(
    (field) => field.required && !fieldValues.value[field.name]?.trim() && !(field.isSecret && existingFieldValue(field.name)?.hasValue),
  );

  if (missingRequired.length > 0) {
    errorMessage.value = `Missing required field(s): ${missingRequired.map((field) => field.label).join(', ')}.`;
    return;
  }

  emit('submit', selectedKey.value, fieldValues.value);
}
</script>

<template>
  <div class="modal-backdrop" @click.self="emit('cancel')">
    <div class="modal">
      <h2>{{ editing ? `Edit ${editing.displayName}` : 'Add DNS provider' }}</h2>

      <div v-if="errorMessage" class="status error">{{ errorMessage }}</div>

      <div class="field">
        <label for="dns-provider-select">Provider</label>
        <select id="dns-provider-select" v-model="selectedKey" :disabled="Boolean(editing)">
          <option v-for="provider in availableProviders" :key="provider.key" :value="provider.key">{{ provider.displayName }}</option>
        </select>
        <p v-if="!editing && availableProviders.length === 0" class="help">Every DNS provider is already configured.</p>
      </div>

      <div v-for="field in selectedDescriptor?.fields" :key="field.name" class="field">
        <label :for="'dns-field-' + field.name">
          {{ field.label }}
          <span v-if="field.required" class="required-marker">*</span>
        </label>
        <DnsZoneListField v-if="field.isZoneList" v-model="fieldValues[field.name]" />
        <input
          v-else
          :id="'dns-field-' + field.name"
          :type="field.isSecret ? 'password' : 'text'"
          v-model="fieldValues[field.name]"
          :placeholder="fieldPlaceholder(field)"
        />
        <HelpTip v-if="field.helpText">{{ field.helpText }}</HelpTip>
      </div>

      <div class="modal-actions">
        <button type="button" class="secondary" @click="emit('cancel')">Cancel</button>
        <button type="button" :disabled="!selectedKey" @click="submit">{{ editing ? 'Save changes' : 'Add provider' }}</button>
      </div>
    </div>
  </div>
</template>
