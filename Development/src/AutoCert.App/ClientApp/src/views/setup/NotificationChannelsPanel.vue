<script setup lang="ts">
import { ref, watch } from 'vue';

import type { EmailSettings } from '@/api/types';
import { useSettingsSave } from '@/composables/useSettingsSave';
import EmailChannelFields from '@/views/setup/EmailChannelFields.vue';

const props = defineProps<{
  email: EmailSettings;
  recipientGroupCount: number;
}>();
const emit = defineEmits<{ saved: [message: string]; failed: [message: string] }>();

const { saving, save } = useSettingsSave(emit);

const email = ref<EmailSettings>(blankEmail());

function blankEmail(): EmailSettings {
  return {
    provider: 'None',
    graphSenderUserPrincipalName: '',
    smtpHost: '',
    smtpPort: 587,
    smtpUseSsl: true,
    smtpUsername: '',
    smtpPassword: '',
    smtpPasswordConfigured: false,
    smtpFromAddress: '',
  };
}

// Secrets are never echoed back by GetSettings, so the plaintext fields always start blank and the
// "…Configured" flags carry whether one is already stored.
watch(
  () => props.email,
  (current) => {
    email.value = {
      provider: current.provider,
      graphSenderUserPrincipalName: current.graphSenderUserPrincipalName ?? '',
      smtpHost: current.smtpHost ?? '',
      smtpPort: current.smtpPort,
      smtpUseSsl: current.smtpUseSsl,
      smtpUsername: current.smtpUsername ?? '',
      smtpPassword: '',
      smtpPasswordConfigured: current.smtpPasswordConfigured,
      smtpFromAddress: current.smtpFromAddress ?? '',
    };
  },
  { immediate: true },
);

/** The first thing wrong with the form, or null when it is ready to save. */
function findValidationError(): string | null {
  const mail = email.value;

  if (mail.provider === 'None') {
    return null;
  }

  if (props.recipientGroupCount === 0) {
    return 'Add at least one recipient group below before enabling an e-mail provider.';
  }

  if (mail.provider === 'Graph' && !mail.graphSenderUserPrincipalName?.trim()) {
    return 'A Graph sender mailbox (user principal name) is required for the Graph e-mail provider.';
  }

  if (mail.provider === 'Smtp') {
    if (!mail.smtpHost?.trim()) {
      return 'An SMTP host is required for the SMTP e-mail provider.';
    }

    if (mail.smtpUsername?.trim() && !mail.smtpPassword?.trim() && !mail.smtpPasswordConfigured) {
      return 'An SMTP password is required when an SMTP username is configured.';
    }
  }

  return null;
}

async function saveChannels() {
  const validationError = findValidationError();

  if (validationError) {
    emit('failed', validationError);
    return;
  }

  const mail = email.value;

  await save(
    {
      email: {
        provider: mail.provider,
        graphSenderUserPrincipalName: mail.provider === 'Graph' ? (mail.graphSenderUserPrincipalName ?? '').trim() : '',
        smtpHost: mail.provider === 'Smtp' ? (mail.smtpHost ?? '').trim() : '',
        smtpPort: mail.smtpPort,
        smtpUseSsl: mail.smtpUseSsl,
        smtpUsername: mail.provider === 'Smtp' ? (mail.smtpUsername ?? '').trim() : '',
        smtpPassword: mail.provider === 'Smtp' ? (mail.smtpPassword ?? '').trim() : '',
        smtpPasswordConfigured: mail.smtpPasswordConfigured,
        smtpFromAddress: mail.provider === 'Smtp' ? (mail.smtpFromAddress ?? '').trim() : '',
      },
    },
    'E-mail channel settings saved.',
    'Save failed.',
    () => {
      // Mirror what a restart+reload would show — the "…Configured" flag flips on, the plaintext
      // field blanks out — instead of waiting for one.
      mail.smtpPasswordConfigured = mail.smtpPasswordConfigured || (mail.provider === 'Smtp' && !!mail.smtpPassword?.trim());
      mail.smtpPassword = '';
    },
  );
}
</script>

<template>
  <form @submit.prevent="saveChannels">
    <EmailChannelFields v-model="email">
      <template #actions>
        <button type="submit" :disabled="saving">{{ saving ? 'Saving…' : 'Save channel' }}</button>
      </template>
    </EmailChannelFields>
  </form>
</template>
