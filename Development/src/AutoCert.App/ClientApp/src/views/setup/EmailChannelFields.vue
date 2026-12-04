<script setup lang="ts">
import HelpTip from '@/components/HelpTip.vue';
import type { EmailProviderName, EmailSettings } from '@/api/types';

const settings = defineModel<EmailSettings>({ required: true });

const providerOptions: { value: EmailProviderName; label: string }[] = [
  { value: 'None', label: 'Disabled' },
  { value: 'Graph', label: "Microsoft Graph (sendMail, as the bot's own identity)" },
  { value: 'Smtp', label: 'SMTP relay' },
];

/** A configured secret is never echoed back, so the placeholder is the only hint that one exists. */
function passwordPlaceholder(): string {
  return settings.value.smtpPasswordConfigured ? '•••••••• (unchanged if left blank)' : 'Password';
}
</script>

<template>
  <div class="panel">
    <h2>Email channel</h2>
    <div class="field">
      <label for="email-provider">Provider</label>
      <select id="email-provider" v-model="settings.provider">
        <option v-for="option in providerOptions" :key="option.value" :value="option.value">{{ option.label }}</option>
      </select>
      <HelpTip>Shared by every recipient group below — add at least one recipient group before enabling a provider.</HelpTip>
    </div>
    <template v-if="settings.provider === 'Graph'">
      <div class="field">
        <label for="email-graph-sender">Sender mailbox (user principal name)</label>
        <input id="email-graph-sender" type="text" v-model="settings.graphSenderUserPrincipalName" placeholder="autocert@yourdomain.com" />
        <HelpTip>
          Requires the <code>Mail.Send</code> Microsoft Graph application permission, admin-consented for the bot's own identity —
          see docs/features/notifications/README.md.
        </HelpTip>
      </div>
    </template>
    <template v-if="settings.provider === 'Smtp'">
      <div class="field">
        <label for="email-smtp-host">SMTP host</label>
        <input id="email-smtp-host" type="text" v-model="settings.smtpHost" placeholder="smtp.yourdomain.com" />
      </div>
      <div class="field">
        <label for="email-smtp-port">SMTP port</label>
        <input id="email-smtp-port" type="number" v-model.number="settings.smtpPort" />
      </div>
      <div class="field">
        <label style="display: inline-flex; align-items: center; gap: 0.4rem; font-weight: 400">
          <input type="checkbox" v-model="settings.smtpUseSsl" style="width: auto" />
          Use TLS (STARTTLS)
        </label>
      </div>
      <div class="field">
        <label for="email-smtp-username">Username</label>
        <input id="email-smtp-username" type="text" v-model="settings.smtpUsername" placeholder="Optional if the relay allows anonymous submission" />
      </div>
      <div class="field">
        <label for="email-smtp-password">Password</label>
        <input id="email-smtp-password" type="password" v-model="settings.smtpPassword" :placeholder="passwordPlaceholder()" />
      </div>
      <div class="field">
        <label for="email-smtp-from">From address</label>
        <input id="email-smtp-from" type="email" v-model="settings.smtpFromAddress" placeholder="Defaults to the username above" />
      </div>
    </template>

    <slot name="actions" />
  </div>
</template>
