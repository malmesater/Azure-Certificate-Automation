<script setup lang="ts">
import { computed, ref, watch } from 'vue';

import HelpTip from '@/components/HelpTip.vue';
import type { ProviderFieldValue, ServiceDeskProviderDescriptor, ServiceDeskTargetSummary, WebhookEventName } from '@/api/types';
import { WEBHOOK_EVENT_OPTIONS } from '@/utils/notifications';

const props = defineProps<{
  catalog: ServiceDeskProviderDescriptor[];
  editing?: ServiceDeskTargetSummary | null;
}>();

const emit = defineEmits<{
  submit: [payload: {
    id: string | null;
    providerKey: string;
    baseUrl: string;
    label: string;
    events: WebhookEventName[];
    fields: Record<string, string>;
  }];
  cancel: [];
}>();

const selectedKey = ref(props.editing?.providerKey ?? props.catalog[0]?.key ?? '');
const baseUrl = ref(props.editing?.baseUrl ?? '');
const label = ref(props.editing?.label ?? '');
const events = ref<WebhookEventName[]>(props.editing ? [...props.editing.events] : WEBHOOK_EVENT_OPTIONS.map((option) => option.value));
const fieldValues = ref<Record<string, string>>({});
const errorMessage = ref('');

const selectedDescriptor = computed(() => props.catalog.find((provider) => provider.key === selectedKey.value));

/** The value already stored for a field, but only while the selected provider is the one being edited. */
function existingFieldValue(name: string): ProviderFieldValue | undefined {
  if (!props.editing || props.editing.providerKey !== selectedKey.value) {
    return undefined;
  }

  return props.editing.fields.find((field) => field.name === name);
}

function resetFieldValues() {
  const values: Record<string, string> = {};

  selectedDescriptor.value?.fields.forEach((field) => {
    const existing = existingFieldValue(field.name);
    // Secrets are never echoed back, so they always start blank and the placeholder carries
    // whether one is already stored.
    values[field.name] = field.isSecret ? '' : (existing?.value ?? field.defaultValue ?? '');
  });

  fieldValues.value = values;
}

watch(selectedKey, resetFieldValues, { immediate: true });

function fieldPlaceholder(field: { name: string; isSecret: boolean; defaultValue?: string | null }): string {
  if (!field.isSecret) {
    return field.defaultValue ?? '';
  }

  return existingFieldValue(field.name)?.hasValue ? '•••••••• (unchanged if left blank)' : '';
}

/** A field counts as filled if it was typed in now, or is an already-stored secret left blank. */
function hasValue(name: string): boolean {
  const field = selectedDescriptor.value?.fields.find((candidate) => candidate.name === name);

  return !!fieldValues.value[name]?.trim() || (!!field?.isSecret && !!existingFieldValue(name)?.hasValue);
}

function labelFor(name: string): string {
  return selectedDescriptor.value?.fields.find((field) => field.name === name)?.label ?? name;
}

/** The first thing wrong with the form, or null when it is ready to submit. Mirrors the backend's rules. */
function findValidationError(): string | null {
  const descriptor = selectedDescriptor.value;

  if (!descriptor) {
    return 'Select a service desk provider.';
  }

  if (!baseUrl.value.trim() && !props.editing) {
    return 'A base URL is required.';
  }

  if (events.value.length === 0) {
    return 'Select at least one event.';
  }

  const missingRequired = descriptor.fields.filter((field) => field.required && !hasValue(field.name));

  if (missingRequired.length > 0) {
    return `Missing required field(s): ${missingRequired.map((field) => field.label).join(', ')}.`;
  }

  if (descriptor.anyOfRequiredFields.length > 0 && !descriptor.anyOfRequiredFields.some(hasValue)) {
    return `${descriptor.displayName} requires at least one of: ${descriptor.anyOfRequiredFields.map(labelFor).join(', ')}.`;
  }

  return null;
}

function submit() {
  errorMessage.value = findValidationError() ?? '';

  if (errorMessage.value) {
    return;
  }

  // Blank fields are omitted rather than sent empty: that is what tells the backend to keep an
  // existing secret, and to fall back to a field's catalog default.
  const fields = Object.fromEntries(
    Object.entries(fieldValues.value)
      .map(([name, value]) => [name, value.trim()])
      .filter(([, value]) => value !== ''),
  );

  emit('submit', {
    id: props.editing?.id ?? null,
    providerKey: selectedKey.value,
    baseUrl: baseUrl.value.trim(),
    label: label.value.trim(),
    events: events.value,
    fields,
  });
}
</script>

<template>
  <div class="modal-backdrop" @click.self="emit('cancel')">
    <div class="modal">
      <h2>{{ editing ? 'Edit service desk' : 'Add service desk' }}</h2>

      <div v-if="errorMessage" class="status error">{{ errorMessage }}</div>

      <div class="field">
        <label for="service-desk-provider">Provider</label>
        <select id="service-desk-provider" v-model="selectedKey">
          <option v-for="provider in catalog" :key="provider.key" :value="provider.key">{{ provider.displayName }}</option>
        </select>
        <p v-if="selectedDescriptor?.docsUrl" class="help">
          <a :href="selectedDescriptor.docsUrl" target="_blank" rel="noopener noreferrer">{{ selectedDescriptor.displayName }} API documentation</a>
        </p>
      </div>

      <div class="field">
        <label for="service-desk-target-label">Name (optional)</label>
        <input id="service-desk-target-label" type="text" v-model="label" placeholder="e.g. Zammad — failures" />
      </div>

      <div class="field">
        <label for="service-desk-base-url">Base URL</label>
        <input
          id="service-desk-base-url"
          type="text"
          v-model="baseUrl"
          :placeholder="selectedDescriptor?.baseUrlPlaceholder ?? 'https://yourinstance.example.com/'"
        />
      </div>

      <div v-for="field in selectedDescriptor?.fields" :key="field.name" class="field">
        <label :for="'service-desk-field-' + field.name">
          {{ field.label }}
          <span v-if="field.required" class="required-marker">*</span>
        </label>
        <textarea
          v-if="field.isMultiline"
          :id="'service-desk-field-' + field.name"
          v-model="fieldValues[field.name]"
          rows="4"
          spellcheck="false"
          style="font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace"
          :placeholder="fieldPlaceholder(field)"
        ></textarea>
        <input
          v-else
          :id="'service-desk-field-' + field.name"
          :type="field.isSecret ? 'password' : 'text'"
          v-model="fieldValues[field.name]"
          :placeholder="fieldPlaceholder(field)"
        />
        <HelpTip v-if="field.helpText">{{ field.helpText }}</HelpTip>
      </div>

      <div class="field">
        <label>Events to open tickets for</label>
        <div v-for="option in WEBHOOK_EVENT_OPTIONS" :key="option.value" style="margin-bottom: 0.35rem">
          <label style="display: inline-flex; align-items: center; gap: 0.4rem; font-weight: 400">
            <input type="checkbox" :value="option.value" v-model="events" style="width: auto" />
            {{ option.label }}
          </label>
        </div>
      </div>

      <div class="modal-actions">
        <button type="button" class="secondary" @click="emit('cancel')">Cancel</button>
        <button type="button" :disabled="!selectedKey" @click="submit">{{ editing ? 'Save changes' : 'Add service desk' }}</button>
      </div>
    </div>
  </div>
</template>
