<script setup lang="ts">
import { computed } from 'vue';
import { CalendarDays, Copy, Fingerprint, KeyRound, RotateCw, Settings, ShieldCheck, Trash2, X } from 'lucide-vue-next';

import type { CallerCapabilities, CertificateItem } from '@/api/types';
import { formatDateTime, getValidityDays } from '@/utils/certificates';

import StatusBadge from './StatusBadge.vue';

const props = defineProps<{
  certificate: CertificateItem | null;
  busy: boolean;
  capabilities: CallerCapabilities;
}>();

const emit = defineEmits<{
  close: [];
  renew: [certificate: CertificateItem];
  revoke: [certificate: CertificateItem];
  editSettings: [certificate: CertificateItem];
}>();

interface MetadataRow {
  key: string;
  label: string;
  value: string;
  mono?: boolean;
}

const customTags = computed(() =>
  Object.entries(props.certificate?.tags ?? {})
    .slice()
    .sort(([left], [right]) => left.localeCompare(right)),
);

const metadataRows = computed<MetadataRow[]>(() => {
  const certificate = props.certificate;

  if (!certificate) {
    return [];
  }

  const rows: MetadataRow[] = [];

  rows.push({ key: 'vault', label: 'Key Vault', value: certificate.vaultName });

  if (certificate.dnsProviderName) {
    rows.push({ key: 'dnsProvider', label: 'DNS provider', value: certificate.dnsProviderName });
  }

  if (certificate.dnsAlias) {
    rows.push({ key: 'dnsAlias', label: 'DNS alias', value: certificate.dnsAlias });
  }

  if (certificate.acmeEndpoint) {
    rows.push({ key: 'acmeEndpoint', label: 'ACME endpoint', value: certificate.acmeEndpoint, mono: true });
  }

  if (certificate.profile) {
    rows.push({ key: 'profile', label: 'ACME profile', value: certificate.profile });
  }

  rows.push({ key: 'rotationEnabled', label: 'Automatic rotation', value: certificate.rotationEnabled ? 'Enabled' : 'Disabled' });

  rows.push({
    key: 'issuedBy',
    label: 'Issued by AutoCert',
    value: certificate.isIssuedByAutoCert ? (certificate.isSameEndpoint ? 'Yes' : 'Yes (different ACME account)') : 'No',
  });

  return rows;
});

async function copyToClipboard(value: string) {
  try {
    await navigator.clipboard.writeText(value);
  } catch {
    // Clipboard access denied or unavailable — not worth surfacing as an error.
  }
}
</script>

<template>
  <Teleport to="body">
    <div v-if="certificate" class="drawer-shell" role="dialog" aria-modal="true" aria-labelledby="certificate-details-heading">
      <button class="drawer-scrim" type="button" title="Close details" @click="emit('close')" />
      <aside class="drawer">
        <header class="drawer__header">
          <div>
            <div class="eyebrow">Certificate</div>
            <h2 id="certificate-details-heading">{{ certificate.name }}</h2>
          </div>
          <button class="icon-only-button" type="button" title="Close details" @click="emit('close')">
            <X :size="18" aria-hidden="true" />
          </button>
        </header>

        <div class="drawer__status-line">
          <StatusBadge :certificate="certificate" />
          <span>Expires {{ formatDateTime(certificate.expiresOn) }}</span>
        </div>

        <section class="detail-section">
          <div class="detail-section__heading">
            <h3>DNS names</h3>
            <button class="copy-button" type="button" title="Copy DNS names" @click="copyToClipboard(certificate.dnsNames.join('\n'))">
              <Copy :size="15" aria-hidden="true" />
            </button>
          </div>
          <div class="dns-list dns-list--stacked">
            <span v-for="dnsName in certificate.dnsNames" :key="dnsName" class="dns-chip">{{ dnsName }}</span>
          </div>
        </section>

        <section class="detail-grid" aria-label="Certificate metadata">
          <div class="detail-item">
            <CalendarDays :size="17" aria-hidden="true" />
            <div>
              <span>Created</span>
              <strong>{{ formatDateTime(certificate.createdOn) }}</strong>
            </div>
          </div>
          <div class="detail-item">
            <ShieldCheck :size="17" aria-hidden="true" />
            <div>
              <span>Validity</span>
              <strong>{{ getValidityDays(certificate) }} days left</strong>
            </div>
          </div>
          <div class="detail-item">
            <KeyRound :size="17" aria-hidden="true" />
            <div>
              <span>Key</span>
              <strong>{{ certificate.keyType ?? '—' }} {{ certificate.keySize ? `${certificate.keySize} bit` : (certificate.keyCurveName ?? '') }}</strong>
            </div>
          </div>
          <div class="detail-item">
            <RotateCw :size="17" aria-hidden="true" />
            <div>
              <span>Key reuse</span>
              <strong>{{ certificate.reuseKey === true ? 'Enabled' : certificate.reuseKey === false ? 'Disabled' : 'Unknown' }}</strong>
            </div>
          </div>
          <div class="detail-item detail-item--wide">
            <Fingerprint :size="17" aria-hidden="true" />
            <div>
              <span>Thumbprint</span>
              <strong>{{ certificate.x509Thumbprint ?? '—' }}</strong>
            </div>
            <button v-if="certificate.x509Thumbprint" class="copy-button" type="button" title="Copy thumbprint" @click="copyToClipboard(certificate.x509Thumbprint)">
              <Copy :size="15" aria-hidden="true" />
            </button>
          </div>
        </section>

        <section v-if="metadataRows.length > 0" class="detail-section">
          <h3>Metadata</h3>
          <dl class="metadata-list">
            <div v-for="row in metadataRows" :key="row.key" class="metadata-row" :class="{ 'metadata-row--stacked': row.mono }">
              <dt>{{ row.label }}</dt>
              <dd><span :class="{ 'metadata-value--mono': row.mono }">{{ row.value }}</span></dd>
            </div>
          </dl>
        </section>

        <section v-if="customTags.length > 0" class="detail-section">
          <h3>Tags</h3>
          <dl class="metadata-list">
            <div v-for="[key, value] in customTags" :key="key" class="metadata-row">
              <dt>{{ key }}</dt>
              <dd>{{ value || '—' }}</dd>
            </div>
          </dl>
        </section>

        <footer class="drawer__footer">
          <button v-if="capabilities.canIssueCertificate" class="icon-button" type="button" :disabled="busy" @click="emit('editSettings', certificate)">
            <Settings :size="16" aria-hidden="true" />
            <span>Edit settings</span>
          </button>
          <button v-if="capabilities.canIssueCertificate" class="icon-button" type="button" :disabled="busy" @click="emit('renew', certificate)">
            <RotateCw :size="16" aria-hidden="true" />
            <span>Renew</span>
          </button>
          <button v-if="capabilities.canRevokeCertificate" class="icon-button" type="button" :disabled="busy" @click="emit('revoke', certificate)">
            <Trash2 :size="16" aria-hidden="true" />
            <span>Revoke</span>
          </button>
        </footer>
      </aside>
    </div>
  </Teleport>
</template>
