<script setup lang="ts">
import { onMounted, ref, watch } from 'vue';

import HelpTip from '@/components/HelpTip.vue';
import { getCertificates } from '@/api/client';
import type { CertificateItem, EntraCredentialKind, EntraCredentialTargetItem, EntraCredentialType } from '@/api/types';
import ScopeSelectField from '@/components/ScopeSelectField.vue';

const props = defineProps<{
  objectId: string;
  appId: string;
  displayName: string;
  kind: EntraCredentialKind;
  editing?: EntraCredentialTargetItem | null;
  /**
   * Restricts the credential type to "App Proxy certificate" only, hiding client secret/certificate —
   * set from the App Proxies page. Generic client secret/certificate rotation is managed from the
   * Entra ID Applications page instead, since App Proxy certificate rotation is a distinct
   * mechanism (Graph beta, single-slot replace, requires a verified custom domain) that doesn't mix
   * meaningfully with the other two in one picker.
   */
  restrictToAppProxyCertificate?: boolean;
}>();

const emit = defineEmits<{
  submit: [
    payload: {
      credentialType: EntraCredentialType;
      certificateName?: string;
      rotateWithinDays: number;
      credentialLifetimeDays: number;
      credentialNamePrefix: string;
      scope: string;
      enabled: boolean;
    },
  ];
  cancel: [];
}>();

const defaultCredentialType: EntraCredentialType = props.restrictToAppProxyCertificate ? 'AppProxyCertificate' : 'Secret';
const credentialType = ref<EntraCredentialType>(props.editing?.credentialType ?? defaultCredentialType);
const certificateName = ref(props.editing?.certificateName ?? '');
const certificates = ref<CertificateItem[]>([]);
const certificatesLoadError = ref('');
const rotateWithinDays = ref(props.editing?.rotateWithinDays ?? 30);
const credentialLifetimeDays = ref(props.editing?.credentialLifetimeDays ?? 180);
const credentialNamePrefix = ref(props.editing?.credentialNamePrefix ?? '');
const scope = ref(props.editing?.scope ?? '');
const enabled = ref(props.editing?.enabled ?? true);
const errorMessage = ref('');

const credentialLifetimeOptions = [
  { value: 90, label: '3 months (90 days)' },
  { value: 180, label: '6 months (180 days) — Default' },
  { value: 365, label: '12 months (365 days)' },
  { value: 545, label: '18 months (545 days)' },
  { value: 730, label: '24 months (730 days)' },
];

onMounted(async () => {
  try {
    certificates.value = await getCertificates();
  } catch {
    certificatesLoadError.value = 'Failed to load certificates. Refresh the page and try again.';
  }
});

watch(
  () => props.editing,
  (target) => {
    credentialType.value = target?.credentialType ?? defaultCredentialType;
    certificateName.value = target?.certificateName ?? '';
    rotateWithinDays.value = target?.rotateWithinDays ?? 30;
    credentialLifetimeDays.value = target?.credentialLifetimeDays ?? 180;
    credentialNamePrefix.value = target?.credentialNamePrefix ?? '';
    scope.value = target?.scope ?? '';
    enabled.value = target?.enabled ?? true;
  },
);

function submit() {
  errorMessage.value = '';

  if ((credentialType.value === 'Certificate' || credentialType.value === 'AppProxyCertificate') && !certificateName.value) {
    errorMessage.value = 'Select a certificate to attach.';
    return;
  }

  if (!Number.isFinite(rotateWithinDays.value) || rotateWithinDays.value <= 0) {
    errorMessage.value = 'Rotate-within-days must be greater than zero.';
    return;
  }

  if (credentialNamePrefix.value.trim().length > 60) {
    errorMessage.value = 'Secret name must be 60 characters or fewer.';
    return;
  }

  emit('submit', {
    credentialType: credentialType.value,
    certificateName: credentialType.value === 'Certificate' || credentialType.value === 'AppProxyCertificate' ? certificateName.value : undefined,
    rotateWithinDays: rotateWithinDays.value,
    credentialLifetimeDays: credentialLifetimeDays.value,
    credentialNamePrefix: credentialNamePrefix.value.trim(),
    scope: scope.value.trim(),
    enabled: enabled.value,
  });
}
</script>

<template>
  <div class="modal-backdrop" @click.self="emit('cancel')">
    <div class="modal">
      <h2>{{ editing ? 'Edit rotation' : 'Manage rotation' }}</h2>

      <div v-if="errorMessage" class="status error">{{ errorMessage }}</div>

      <div class="field">
        <label>Object</label>
        <p class="help">{{ displayName || appId }}</p>
      </div>

      <div class="field">
        <label for="entra-credential-type">Credential type</label>
        <select id="entra-credential-type" v-model="credentialType" :disabled="Boolean(editing)">
          <option v-if="!restrictToAppProxyCertificate || editing?.credentialType === 'Secret'" value="Secret">Client secret</option>
          <option v-if="!restrictToAppProxyCertificate || editing?.credentialType === 'Certificate'" value="Certificate">Certificate</option>
          <option v-if="restrictToAppProxyCertificate || editing?.credentialType === 'AppProxyCertificate'" value="AppProxyCertificate">App Proxy certificate</option>
        </select>
        <p v-if="restrictToAppProxyCertificate && !editing" class="help">
          Client secret and certificate rotation for this object are managed from the Entra ID Applications page.
        </p>
        <HelpTip v-if="credentialType === 'Certificate'">
          The bot attaches the selected certificate's current public key as a certificate credential (keyCredential)
          on this object, and re-attaches it automatically whenever that certificate is renewed.
        </HelpTip>
        <HelpTip v-else-if="credentialType === 'AppProxyCertificate'">
          The bot replaces this app's Application Proxy custom-domain certificate (including its private key) with
          the selected Key Vault certificate whenever it's renewed. Only applies to apps published on a verified
          custom domain — apps on the default *.msappproxy.net domain have nothing to replace.
        </HelpTip>
      </div>

      <div v-if="credentialType === 'Certificate' || credentialType === 'AppProxyCertificate'" class="field">
        <label for="entra-credential-certificate">Certificate</label>
        <select
          id="entra-credential-certificate"
          v-model="certificateName"
          :disabled="Boolean(editing)"
        >
          <option value="" disabled>Select a certificate…</option>
          <option v-for="certificate in certificates" :key="certificate.name" :value="certificate.name">
            {{ certificate.name }} ({{ certificate.dnsNames.join(', ') }})
          </option>
        </select>
        <p v-if="certificatesLoadError" class="status error">{{ certificatesLoadError }}</p>
        <p v-else-if="certificates.length === 0" class="help">
          No certificates found. Add one on the Certificates page first.
        </p>
      </div>

      <div class="field">
        <label for="entra-rotate-within-days">Rotate within (days)</label>
        <input id="entra-rotate-within-days" type="number" min="1" v-model.number="rotateWithinDays" />
        <HelpTip>The bot proactively rotates the credential once it's within this many days of expiring.</HelpTip>
      </div>

      <div v-if="credentialType === 'Secret'" class="field">
        <label for="entra-credential-lifetime">Secret lifetime</label>
        <select id="entra-credential-lifetime" v-model.number="credentialLifetimeDays">
          <option v-for="option in credentialLifetimeOptions" :key="option.value" :value="option.value">
            {{ option.label }}
          </option>
        </select>
        <HelpTip>How long each newly-generated client secret is valid for.</HelpTip>
      </div>

      <div v-if="credentialType === 'Secret'" class="field">
        <label for="entra-credential-name-prefix">Secret name (optional)</label>
        <input id="entra-credential-name-prefix" type="text" v-model="credentialNamePrefix" placeholder="e.g. Provisioning" maxlength="60" />
        <HelpTip>
          Shown as "Description" in the Entra portal. The bot always appends the rotation date, so
          a name of "Provisioning" becomes "Provisioning-{yyyy-MM-dd}". Leave blank to keep the
          default "Generated By AutoCertBot {yyyy-MM-dd}".
        </HelpTip>
      </div>

      <ScopeSelectField id="entra-credential-scope" v-model="scope" subject="credential target" />

      <div class="field">
        <label><input type="checkbox" v-model="enabled" /> Enabled</label>
        <HelpTip>Disabled registrations stay listed but are skipped by rotation.</HelpTip>
      </div>

      <div class="modal-actions">
        <button type="button" class="secondary" @click="emit('cancel')">Cancel</button>
        <button type="button" @click="submit">{{ editing ? 'Save changes' : 'Start managing rotation' }}</button>
      </div>
    </div>
  </div>
</template>
