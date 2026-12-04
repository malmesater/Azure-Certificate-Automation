<script setup lang="ts">
import { ref } from 'vue';

import HelpTip from '@/components/HelpTip.vue';
import type { WebhookEventName, WebhookPayloadType, WebhookTargetSummary } from '@/api/types';
import { WEBHOOK_EVENT_OPTIONS } from '@/utils/notifications';

const props = defineProps<{
  editing?: WebhookTargetSummary | null;
}>();

const emit = defineEmits<{
  submit: [payload: { id: string | null; endpoint: string; label: string; events: WebhookEventName[]; payloadType: WebhookPayloadType }];
  cancel: [];
}>();

const payloadTypeOptions: { value: WebhookPayloadType; label: string }[] = [
  { value: 'Auto', label: 'Auto-detect from endpoint URL' },
  { value: 'Slack', label: 'Slack (incoming webhook)' },
  { value: 'Teams', label: 'Microsoft Teams (workflow / incoming webhook)' },
  { value: 'Generic', label: 'Generic JSON' },
];

const label = ref(props.editing?.label ?? '');
const endpoint = ref('');
const payloadType = ref<WebhookPayloadType>(props.editing?.payloadType ?? 'Auto');
const events = ref<WebhookEventName[]>(props.editing ? [...props.editing.events] : WEBHOOK_EVENT_OPTIONS.map((o) => o.value));
const errorMessage = ref('');

function endpointPlaceholder(): string {
  return props.editing ? '•••••••• (unchanged if left blank)' : 'https://hooks.slack.com/services/…';
}

function submit() {
  errorMessage.value = '';

  if (!endpoint.value.trim() && !props.editing) {
    errorMessage.value = 'A webhook URL is required.';
    return;
  }

  if (events.value.length === 0) {
    errorMessage.value = 'Select at least one event.';
    return;
  }

  emit('submit', {
    id: props.editing?.id ?? null,
    endpoint: endpoint.value.trim(),
    label: label.value.trim(),
    events: events.value,
    payloadType: payloadType.value,
  });
}
</script>

<template>
  <div class="modal-backdrop" @click.self="emit('cancel')">
    <div class="modal">
      <h2>{{ editing ? 'Edit webhook target' : 'Add webhook target' }}</h2>

      <div v-if="errorMessage" class="status error">{{ errorMessage }}</div>

      <div class="field">
        <label for="webhook-target-label">Name (optional)</label>
        <input id="webhook-target-label" type="text" v-model="label" placeholder="e.g. Teams — failures" />
      </div>

      <div class="field">
        <label for="webhook-target-endpoint">Webhook URL</label>
        <input id="webhook-target-endpoint" type="password" v-model="endpoint" :placeholder="endpointPlaceholder()" />
        <HelpTip>A Slack incoming webhook, Teams incoming webhook, or any HTTP endpoint that accepts a JSON POST.</HelpTip>
      </div>

      <div class="field">
        <label for="webhook-target-payload-type">Payload format</label>
        <select id="webhook-target-payload-type" v-model="payloadType">
          <option v-for="option in payloadTypeOptions" :key="option.value" :value="option.value">{{ option.label }}</option>
        </select>
      </div>

      <div class="field">
        <label>Events to notify on</label>
        <div v-for="option in WEBHOOK_EVENT_OPTIONS" :key="option.value" style="margin-bottom: 0.35rem">
          <label style="display: inline-flex; align-items: center; gap: 0.4rem; font-weight: 400">
            <input type="checkbox" :value="option.value" v-model="events" style="width: auto" />
            {{ option.label }}
          </label>
        </div>
      </div>

      <div class="modal-actions">
        <button type="button" class="secondary" @click="emit('cancel')">Cancel</button>
        <button type="button" @click="submit">{{ editing ? 'Save changes' : 'Add target' }}</button>
      </div>
    </div>
  </div>
</template>
