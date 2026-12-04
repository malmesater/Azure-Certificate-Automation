<script setup lang="ts">
import { ref } from 'vue';

import HelpTip from '@/components/HelpTip.vue';
import type { AcmeAccountSummary } from '@/api/types';

const props = defineProps<{
  editing?: AcmeAccountSummary | null;
}>();

const emit = defineEmits<{
  submit: [payload: { id: string | null; name: string; eabKeyId: string; eabHmacKey: string; eabAlgorithm: string; isDefault: boolean }];
  cancel: [];
}>();

const eabAlgorithms = ['HS256', 'HS384', 'HS512'];

const name = ref(props.editing?.name ?? '');
const eabKeyId = ref(props.editing?.eabKeyId ?? '');
const eabHmacKey = ref('');
const eabAlgorithm = ref(props.editing?.eabAlgorithm || 'HS256');
const isDefault = ref(props.editing?.isDefault ?? false);
const errorMessage = ref('');

function hmacKeyPlaceholder(): string {
  return props.editing?.eabHmacKeyConfigured ? '•••••••• (unchanged if left blank)' : 'Only if your CA issued EAB credentials';
}

function submit() {
  errorMessage.value = '';

  // EAB is optional — Let's Encrypt and most public CAs don't use it, and requiring it here left
  // those CAs with no way to register an account at all. Only a half-filled pair is rejected, which
  // mirrors AppSettingsService's server-side check. An existing account with a stored HMAC key
  // counts as having one, since a blank HMAC field there means "keep the current one".
  const hasKeyId = !!eabKeyId.value.trim();
  const hasHmacKey = !!eabHmacKey.value.trim() || !!props.editing?.eabHmacKeyConfigured;

  if (hasKeyId !== hasHmacKey) {
    errorMessage.value = hasKeyId
      ? 'An HMAC key is required alongside a Key ID. Leave both blank for a certificate authority that does not use External Account Binding.'
      : 'A Key ID is required alongside an HMAC key. Leave both blank for a certificate authority that does not use External Account Binding.';
    return;
  }

  emit('submit', {
    id: props.editing?.id ?? null,
    name: name.value.trim(),
    eabKeyId: eabKeyId.value.trim(),
    eabHmacKey: eabHmacKey.value.trim(),
    eabAlgorithm: eabAlgorithm.value,
    isDefault: isDefault.value,
  });
}
</script>

<template>
  <div class="modal-backdrop" @click.self="emit('cancel')">
    <div class="modal">
      <h2>{{ editing ? 'Edit ACME account' : 'Add ACME account' }}</h2>

      <div v-if="errorMessage" class="status error">{{ errorMessage }}</div>

      <p class="help" style="margin-top: 0">
        Most certificate authorities only need one account. Some require a
        separate account — with its own Key ID/HMAC pair — per certificate product (RSA DV, RSA
        OV, EC DV, etc.). Add one entry here per account your CA issued you.
      </p>

      <p class="help">
        The Key ID and HMAC key below are External Account Binding (EAB) credentials. Leave both
        blank unless your CA issued you a pair — Let's Encrypt and most public CAs don't use EAB.
      </p>

      <div class="field">
        <label for="acme-account-name">Name</label>
        <input id="acme-account-name" type="text" v-model="name" placeholder="e.g. RSA OV" />
      </div>

      <div class="field">
        <label for="acme-account-key-id">Key ID <span class="help">(optional)</span></label>
        <input id="acme-account-key-id" type="text" v-model="eabKeyId" placeholder="Only if your CA issued EAB credentials" />
      </div>

      <div class="field">
        <label for="acme-account-hmac-key">HMAC key <span class="help">(optional)</span></label>
        <input id="acme-account-hmac-key" type="password" v-model="eabHmacKey" :placeholder="hmacKeyPlaceholder()" />
      </div>

      <div class="field">
        <label for="acme-account-algorithm">HMAC algorithm</label>
        <select id="acme-account-algorithm" v-model="eabAlgorithm">
          <option v-for="algorithm in eabAlgorithms" :key="algorithm" :value="algorithm">{{ algorithm }}</option>
        </select>
      </div>

      <div class="field">
        <label style="display: inline-flex; align-items: center; gap: 0.4rem; font-weight: 400">
          <input type="checkbox" v-model="isDefault" style="width: auto" />
          Use as the default account
        </label>
        <HelpTip>Certificates that don't explicitly pick an account use whichever one is marked default.</HelpTip>
      </div>

      <div class="modal-actions">
        <button type="button" class="secondary" @click="emit('cancel')">Cancel</button>
        <button type="button" @click="submit">{{ editing ? 'Save changes' : 'Add account' }}</button>
      </div>
    </div>
  </div>
</template>
