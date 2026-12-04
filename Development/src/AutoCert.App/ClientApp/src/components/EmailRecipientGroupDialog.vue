<script setup lang="ts">
import { ref } from 'vue';

import HelpTip from '@/components/HelpTip.vue';
import type { EmailRecipientGroupSummary, WebhookEventName } from '@/api/types';
import { WEBHOOK_EVENT_OPTIONS } from '@/utils/notifications';

import EmailChipListInput from '@/components/EmailChipListInput.vue';

const props = defineProps<{
  editing?: EmailRecipientGroupSummary | null;
}>();

const emit = defineEmits<{
  submit: [payload: { id: string | null; label: string; recipients: string[]; events: WebhookEventName[] }];
  cancel: [];
}>();

const label = ref(props.editing?.label ?? '');
const recipients = ref<string[]>(props.editing ? [...props.editing.recipients] : []);
const events = ref<WebhookEventName[]>(props.editing ? [...props.editing.events] : WEBHOOK_EVENT_OPTIONS.map((o) => o.value));
const errorMessage = ref('');

function submit() {
  errorMessage.value = '';

  if (recipients.value.length === 0) {
    errorMessage.value = 'Add at least one recipient address.';
    return;
  }

  if (events.value.length === 0) {
    errorMessage.value = 'Select at least one event.';
    return;
  }

  emit('submit', {
    id: props.editing?.id ?? null,
    label: label.value.trim(),
    recipients: recipients.value,
    events: events.value,
  });
}
</script>

<template>
  <div class="modal-backdrop" @click.self="emit('cancel')">
    <div class="modal">
      <h2>{{ editing ? 'Edit recipient group' : 'Add recipient group' }}</h2>

      <div v-if="errorMessage" class="status error">{{ errorMessage }}</div>

      <div class="field">
        <label for="recipient-group-label">Name (optional)</label>
        <input id="recipient-group-label" type="text" v-model="label" placeholder="e.g. Ops team" />
      </div>

      <div class="field">
        <label for="recipient-group-recipients">Recipients</label>
        <EmailChipListInput id="recipient-group-recipients" v-model="recipients" placeholder="owner@yourdomain.com" />
        <HelpTip>Type an address and press Enter (or paste a comma-separated list).</HelpTip>
      </div>

      <div class="field">
        <label>Events to send e-mail for</label>
        <div v-for="option in WEBHOOK_EVENT_OPTIONS" :key="option.value" style="margin-bottom: 0.35rem">
          <label style="display: inline-flex; align-items: center; gap: 0.4rem; font-weight: 400">
            <input type="checkbox" :value="option.value" v-model="events" style="width: auto" />
            {{ option.label }}
          </label>
        </div>
      </div>

      <div class="modal-actions">
        <button type="button" class="secondary" @click="emit('cancel')">Cancel</button>
        <button type="button" @click="submit">{{ editing ? 'Save changes' : 'Add group' }}</button>
      </div>
    </div>
  </div>
</template>
