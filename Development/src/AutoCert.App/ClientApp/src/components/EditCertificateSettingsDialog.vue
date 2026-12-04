<script setup lang="ts">
import { ref } from 'vue';

import HelpTip from '@/components/HelpTip.vue';
import type { AcmeAccountSummary, CertificateItem, CertificateSettingsUpdateItem, DnsZoneGroup } from '@/api/types';

const props = defineProps<{
  certificate: CertificateItem;
  dnsZoneGroups: DnsZoneGroup[];
  acmeAccounts: AcmeAccountSummary[];
}>();

const emit = defineEmits<{
  submit: [certificateName: string, update: CertificateSettingsUpdateItem];
  cancel: [];
}>();

const dnsProviderName = ref(props.certificate.dnsProviderName || props.dnsZoneGroups[0]?.dnsProviderName || '');
const rotationEnabled = ref(props.certificate.rotationEnabled);
// Falls back to the default account when the certificate has none recorded yet — the common case
// for a certificate not originally issued by AutoCert.
const acmeAccountId = ref(props.certificate.acmeAccountId || props.acmeAccounts.find((a) => a.isDefault)?.id || props.acmeAccounts[0]?.id || '');
const errorMessage = ref('');

function submit() {
  errorMessage.value = '';

  if (!dnsProviderName.value) {
    errorMessage.value = 'DNS provider is required.';
    return;
  }

  const update: CertificateSettingsUpdateItem = {
    dnsProviderName: dnsProviderName.value,
    rotationEnabled: rotationEnabled.value,
    acmeAccountId: acmeAccountId.value || null,
  };

  emit('submit', props.certificate.name, update);
}
</script>

<template>
  <div class="modal-backdrop" @click.self="emit('cancel')">
    <div class="modal">
      <h2>Edit settings — {{ certificate.name }}</h2>

      <div v-if="errorMessage" class="status error">{{ errorMessage }}</div>

      <div class="field">
        <label for="cert-settings-dns-provider">DNS provider</label>
        <select id="cert-settings-dns-provider" v-model="dnsProviderName">
          <option v-for="group in dnsZoneGroups" :key="group.dnsProviderName" :value="group.dnsProviderName">
            {{ group.dnsProviderName }}
          </option>
        </select>
        <HelpTip>Which DNS provider the ACME DNS-01 challenge is answered through on the next renewal — change this after moving the domain's DNS.</HelpTip>
      </div>

      <div class="field">
        <label><input type="checkbox" v-model="rotationEnabled" /> Automatic rotation</label>
        <HelpTip>
          Disabling this pauses automatic ACME renewal for this certificate — it stays valid and
          keeps being distributed, but won't be renewed on its own until this is turned back on.
        </HelpTip>
      </div>

      <div v-if="acmeAccounts.length > 1" class="field">
        <label for="cert-settings-acme-account">ACME account</label>
        <select id="cert-settings-acme-account" v-model="acmeAccountId">
          <option v-for="account in acmeAccounts" :key="account.id" :value="account.id">
            {{ account.name || account.id }}{{ account.isDefault ? ' (default)' : '' }}
          </option>
        </select>
        <HelpTip>
          Which configured ACME account renews this certificate on its next scheduled rotation —
          set this to match the certificate's actual DNS name/product (e.g. DV vs. OV, RSA
          vs. EC) if it wasn't originally issued by AutoCert.
        </HelpTip>
      </div>

      <div class="modal-actions">
        <button type="button" class="secondary" @click="emit('cancel')">Cancel</button>
        <button type="button" @click="submit">Save changes</button>
      </div>
    </div>
  </div>
</template>
