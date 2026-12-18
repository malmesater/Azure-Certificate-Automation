<script setup lang="ts">
import { computed, ref, watch } from 'vue';

import HelpTip from '@/components/HelpTip.vue';
import type { AcmeAccountSummary, AcmeSettings } from '@/api/types';
import AcmeAccountDialog from '@/components/AcmeAccountDialog.vue';
import SettingsCardList from '@/components/SettingsCardList.vue';
import type { SettingsCardItem } from '@/components/SettingsCardList.vue';
import { newEntryId, upsertById, useSettingsSave } from '@/composables/useSettingsSave';
import { ACME_ENDPOINT_PRESETS, DEFAULT_ACME_ENDPOINT, EC_CURVE_OPTIONS, RSA_KEY_SIZE_OPTIONS } from '@/utils/acmePresets';

const props = defineProps<{ acme: AcmeSettings }>();
const emit = defineEmits<{ saved: [message: string]; failed: [message: string] }>();

const { saving: formSaving, save: saveSettings } = useSettingsSave(emit);
const { saving: accountSaving, save: saveAccount } = useSettingsSave(emit);

const endpointPreset = ref<string>(DEFAULT_ACME_ENDPOINT);
const endpointCustom = ref('');
const contacts = ref('');
const defaultKeyType = ref<'RSA' | 'EC'>('RSA');
const defaultKeySize = ref(2048);
const defaultKeyCurveName = ref('P-256');
const accounts = ref<AcmeAccountSummary[]>([]);

const showAccountDialog = ref(false);
const editingAccount = ref<AcmeAccountSummary | null>(null);

watch(
  () => props.acme,
  (acme) => {
    applyEndpoint(acme.endpoint);
    contacts.value = acme.contacts;
    accounts.value = acme.accounts;
    defaultKeyType.value = acme.defaultKeyType || 'RSA';
    defaultKeySize.value = acme.defaultKeySize || 2048;
    defaultKeyCurveName.value = acme.defaultKeyCurveName || 'P-256';
  },
  { immediate: true },
);

function applyEndpoint(endpoint: string) {
  const matched = ACME_ENDPOINT_PRESETS.find((preset) => preset.value === endpoint);

  endpointPreset.value = matched ? matched.value : 'custom';
  endpointCustom.value = matched ? '' : endpoint;
}

const resolvedEndpoint = computed(() =>
  endpointPreset.value === 'custom' ? endpointCustom.value.trim() : endpointPreset.value,
);

const accountItems = computed<SettingsCardItem[]>(() =>
  accounts.value.map((account) => ({
    key: account.id,
    name: `${account.name || 'ACME account'}${account.isDefault ? ' (default)' : ''}`,
    subtext: `Key ID: ${account.eabKeyId} · ${account.eabAlgorithm}`,
  })),
);

function saveAcme() {
  return saveSettings(
    {
      acme: {
        endpoint: resolvedEndpoint.value,
        contacts: contacts.value.trim(),
        accounts: accounts.value,
        defaultKeyType: defaultKeyType.value,
        defaultKeySize: defaultKeySize.value,
        defaultKeyCurveName: defaultKeyCurveName.value,
      },
    },
    'ACME account settings saved.',
  );
}

function openAccountDialog(accountId?: string) {
  editingAccount.value = accountId ? (accounts.value.find((account) => account.id === accountId) ?? null) : null;
  showAccountDialog.value = true;
}

async function handleAccountSubmit(payload: {
  id: string | null;
  name: string;
  eabKeyId: string;
  eabHmacKey: string;
  eabAlgorithm: string;
  isDefault: boolean;
}) {
  const id = newEntryId(payload.id);

  const ok = await saveAccount({ acmeAccountUpsert: { ...payload, id } }, 'ACME account saved.', 'Save failed.', () => {
    const saved: AcmeAccountSummary = {
      id,
      name: payload.name,
      eabKeyId: payload.eabKeyId,
      eabHmacKeyConfigured: true,
      eabAlgorithm: payload.eabAlgorithm,
      isDefault: payload.isDefault,
    };

    // Exactly one account can be the default, so promoting this one demotes the rest locally too.
    const others = payload.isDefault
      ? accounts.value.map((account) => ({ ...account, isDefault: false }))
      : accounts.value;

    accounts.value = upsertById(others, saved);
  });

  if (ok) {
    showAccountDialog.value = false;
  }
}

function handleAccountRemove(accountId: string) {
  const account = accounts.value.find((candidate) => candidate.id === accountId);

  if (!account || !confirm(`Remove the ACME account "${account.name || account.id}"?`)) {
    return;
  }

  return saveAccount(
    { acmeAccountRemove: account.id },
    'ACME account removed.',
    'Failed to remove the ACME account.',
    () => {
      accounts.value = accounts.value.filter((candidate) => candidate.id !== account.id);
    },
  );
}
</script>

<template>
  <form @submit.prevent="saveAcme">
    <div class="panel">
      <h2>ACME account</h2>
      <div class="field">
        <label for="acme-endpoint-preset">Directory endpoint</label>
        <select id="acme-endpoint-preset" v-model="endpointPreset">
          <option v-for="preset in ACME_ENDPOINT_PRESETS" :key="preset.value" :value="preset.value">{{ preset.label }}</option>
          <option value="custom">Custom endpoint…</option>
        </select>
        <input
          v-if="endpointPreset === 'custom'"
          type="text"
          v-model="endpointCustom"
          style="margin-top: 0.5rem"
          placeholder="https://acme-v02.api.letsencrypt.org/directory"
        />
        <HelpTip>Use staging while testing to avoid Let's Encrypt's production rate limits.</HelpTip>
      </div>
      <div class="field">
        <label for="acme-contacts">Contact e-mail</label>
        <input id="acme-contacts" type="email" v-model="contacts" placeholder="certificates@yourdomain.com" />
        <HelpTip>Just the e-mail address — the "mailto:" prefix is added automatically.</HelpTip>
      </div>
      <div class="field">
        <label for="acme-default-key-type">Default certificate key</label>
        <select id="acme-default-key-type" v-model="defaultKeyType">
          <option value="RSA">RSA</option>
          <option value="EC">EC (elliptic curve)</option>
        </select>
        <select v-if="defaultKeyType === 'RSA'" v-model.number="defaultKeySize" style="margin-top: 0.5rem">
          <option v-for="size in RSA_KEY_SIZE_OPTIONS" :key="size" :value="size">{{ size }}-bit</option>
        </select>
        <select v-else v-model="defaultKeyCurveName" style="margin-top: 0.5rem">
          <option v-for="curve in EC_CURVE_OPTIONS" :key="curve" :value="curve">{{ curve }}</option>
        </select>
        <HelpTip>Pre-fills the key type/size for every new certificate — can still be overridden per certificate when it's issued.</HelpTip>
      </div>
      <button type="submit" :disabled="formSaving">{{ formSaving ? 'Saving…' : 'Save' }}</button>
    </div>
  </form>

  <SettingsCardList
    title="ACME accounts"
    add-label="Add account"
    empty-text='No ACME account configured yet. Click "Add account" to configure the first one — required if your CA needs External Account Binding.'
    :items="accountItems"
    :busy="accountSaving"
    @add="openAccountDialog()"
    @edit="openAccountDialog"
    @remove="handleAccountRemove"
  >
    <template #help>
      External Account Binding (EAB) credentials that link the bot's ACME account(s) to your
      certificate authority. Most CAs (e.g. GlobalSign, Google Trust Services, SSL.com,
      ZeroSSL, DigiCert) only need one. Some, such as Telia CA-Service, require a separate account per
      certificate product (RSA DV, RSA OV, EC DV) — add one entry per account and pick which
      one each certificate uses when it's issued.
    </template>
  </SettingsCardList>

  <AcmeAccountDialog
    v-if="showAccountDialog"
    :editing="editingAccount"
    @submit="handleAccountSubmit"
    @cancel="showAccountDialog = false"
  />
</template>
