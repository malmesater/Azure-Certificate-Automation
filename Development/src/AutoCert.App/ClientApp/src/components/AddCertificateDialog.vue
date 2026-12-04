<script setup lang="ts">
import { computed, ref, watch } from 'vue';

import HelpTip from '@/components/HelpTip.vue';
import type { AcmeAccountSummary, CertificatePolicyItem, DistributionTargetPolicyItem, DnsZoneGroup } from '@/api/types';
import {
  buildAutomationParameters,
  findAutomationIssue,
  resolveAutomationTargetType,
  resolveResourceNameLabel,
} from '@/utils/automationTarget';
import { createCertificateName } from '@/utils/dnsNames';
import { createDefaultAutomationFieldsState, type AutomationFieldsState } from '@/utils/targetTypes';

import AutomationTargetFields from '@/components/AutomationTargetFields.vue';
const props = defineProps<{
  /** Every vault this bot manages certificates in, home vault first. The vault picker only shows
   * up when there's more than one — most deployments only ever have the home vault. */
  vaults: string[];
  dnsZoneGroups: DnsZoneGroup[];
  defaultKeyType: 'RSA' | 'EC';
  defaultKeySize: number;
  defaultKeyCurveName: string;
  /** Every configured ACME account. The account picker only shows up when there's more than one —
   * most deployments only ever configure one account, and should see no new UI at all. */
  acmeAccounts: AcmeAccountSummary[];
  /** True while the parent is issuing — the submit button is disabled so a second click can't issue (and register the automation) twice. */
  submitting?: boolean;
}>();

const emit = defineEmits<{
  submit: [policy: CertificatePolicyItem, automation: DistributionTargetPolicyItem | null];
  cancel: [];
}>();

/** Sentinel `domain` value meaning "the user is typing the domain in by hand" — for a domain not
 * (yet) registered as a DNS zone. */
const CUSTOM_DOMAIN_SENTINEL = '__custom__';

interface DnsNameRow {
  /** Blank = apex/root domain, "*" = wildcard, anything else is prepended as "prefix.domain". */
  prefix: string;
  /** A zone name from `zoneOptions`, or `CUSTOM_DOMAIN_SENTINEL` when typed in manually via `customDomain`. */
  domain: string;
  customDomain: string;
}

/** Every configured DNS zone across all providers, deduped by zone name and sorted A–Z — the domain
 * dropdown's options, the default domain every new DNS name row starts on, and the source for
 * auto-selecting the DNS provider below. Declared ahead of the refs because createDnsNameRow reads
 * it while initialising dnsNameRows. */
const zoneOptions = computed(() => {
  const providerByZone = new Map<string, string>();

  for (const group of props.dnsZoneGroups) {
    for (const zone of group.dnsZones) {
      if (!providerByZone.has(zone.name)) {
        providerByZone.set(zone.name, group.dnsProviderName);
      }
    }
  }

  return [...providerByZone.entries()]
    .map(([zoneName, providerName]) => ({ zoneName, providerName }))
    .sort((left, right) => left.zoneName.localeCompare(right.zoneName));
});

function createDnsNameRow(): DnsNameRow {
  // Start on the first zone alphabetically rather than the disabled "Select domain…" placeholder:
  // most deployments have exactly one zone, where it's the only possible answer anyway, and where
  // there are several it's still one dropdown away. Falls back to the placeholder when no zones are
  // configured at all, which is also what keeps the required-field check below meaningful.
  return { prefix: '', domain: zoneOptions.value[0]?.zoneName ?? '', customDomain: '' };
}

const certificateName = ref('');
const certificateNameEdited = ref(false);
const dnsNameRows = ref<DnsNameRow[]>([createDnsNameRow()]);
const dnsProviderName = ref(props.dnsZoneGroups[0]?.dnsProviderName ?? '');
const dnsProviderEdited = ref(false);
const keyType = ref<'RSA' | 'EC'>(props.defaultKeyType || 'RSA');
const keySize = ref(props.defaultKeySize || 2048);
const keyCurveName = ref(props.defaultKeyCurveName || 'P-256');
const acmeAccountId = ref(props.acmeAccounts.find((a) => a.isDefault)?.id ?? props.acmeAccounts[0]?.id ?? '');
const vaultName = ref(props.vaults[0] ?? '');
const errorMessage = ref('');

const showAdvanced = ref(false);
const setUpAutomation = ref(false);
const automationFields = ref<AutomationFieldsState>(createDefaultAutomationFieldsState());
const automationEnabled = ref(true);

const automationTargetType = computed(() => resolveAutomationTargetType(automationFields.value));
const automationResourceNameLabel = computed(() => resolveResourceNameLabel(automationFields.value));

function resolvedDomain(row: DnsNameRow): string {
  return (row.domain === CUSTOM_DOMAIN_SENTINEL ? row.customDomain : row.domain).trim();
}

function resolvedDnsName(row: DnsNameRow): string {
  const domain = resolvedDomain(row);
  if (!domain) {
    return '';
  }

  const prefix = row.prefix.trim();
  return prefix ? `${prefix}.${domain}` : domain;
}

const dnsNames = computed(() => dnsNameRows.value.map(resolvedDnsName).filter((name) => name.length > 0));

function addDnsNameRow() {
  dnsNameRows.value.push(createDnsNameRow());
}

function removeDnsNameRow(index: number) {
  if (dnsNameRows.value.length > 1) {
    dnsNameRows.value.splice(index, 1);
  }
}

// Auto-fill the certificate name from the first DNS name (support.domain.se -> support-domain-se,
// *.domain.se -> wildcard-domain-se) until the user edits the field themselves. Immediate for the
// same reason as the DNS provider watcher below: the first row now opens with a zone selected, so
// there is already a resolvable DNS name to derive a name from. Without this the dialog would open
// showing a valid domain but an empty name field, and answer an immediate Create with "Certificate
// name is required."
watch(
  dnsNames,
  (names) => {
    if (certificateNameEdited.value) {
      return;
    }

    certificateName.value = names.length > 0 ? createCertificateName(names[0]) : '';
  },
  { immediate: true },
);

// Auto-select the DNS provider that owns the first row's chosen zone, until the user picks one
// themselves — mirrors the certificate-name auto-fill above. Runs immediately because the first row
// now opens with a zone already selected (see createDnsNameRow): without that, dnsProviderName would
// keep its dnsZoneGroups[0] fallback, which is the wrong provider whenever the alphabetically-first
// zone belongs to a different one.
watch(
  () => dnsNameRows.value[0]?.domain,
  (domain) => {
    if (dnsProviderEdited.value || !domain) {
      return;
    }

    const zone = zoneOptions.value.find((option) => option.zoneName === domain);
    if (zone) {
      dnsProviderName.value = zone.providerName;
    }
  },
  { immediate: true },
);

function onCertificateNameInput() {
  certificateNameEdited.value = true;
}

function onDnsProviderInput() {
  dnsProviderEdited.value = true;
}

function submit() {
  if (props.submitting) {
    return;
  }

  errorMessage.value = '';

  if (!certificateName.value.trim()) {
    errorMessage.value = 'Certificate name is required.';
    return;
  }

  if (dnsNames.value.length === 0) {
    errorMessage.value = 'At least one DNS name is required.';
    return;
  }

  if (!dnsProviderName.value) {
    errorMessage.value = 'DNS provider is required.';
    return;
  }

  if (setUpAutomation.value) {
    const issue = findAutomationIssue(automationFields.value);

    if (issue) {
      errorMessage.value = issue.kind === 'resourceName'
        ? `Automation: ${automationResourceNameLabel.value.toLowerCase()} is required.`
        : `Automation: ${issue.text}`;
      return;
    }
  }

  const policy: CertificatePolicyItem = {
    vaultName: vaultName.value || null,
    certificateName: certificateName.value.trim(),
    dnsNames: dnsNames.value,
    dnsProviderName: dnsProviderName.value,
    keyType: keyType.value,
    keySize: keyType.value === 'RSA' ? keySize.value : null,
    keyCurveName: keyType.value === 'EC' ? keyCurveName.value : null,
    acmeAccountId: acmeAccountId.value || null,
  };

  const automation: DistributionTargetPolicyItem | null = setUpAutomation.value
    ? {
        vaultName: vaultName.value || undefined,
        certificateName: policy.certificateName,
        targetType: automationTargetType.value,
        subscriptionId: automationFields.value.subscriptionId.trim(),
        resourceGroup: automationFields.value.resourceGroup.trim(),
        resourceName: automationFields.value.resourceName.trim(),
        parameters: buildAutomationParameters(automationFields.value),
        enabled: automationEnabled.value,
      }
    : null;

  emit('submit', policy, automation);
}
</script>
<template>
  <div class="modal-backdrop" @click.self="emit('cancel')">
    <div class="modal">
      <h2>Add certificate</h2>

      <div v-if="errorMessage" class="status error">{{ errorMessage }}</div>

      <div v-if="vaults.length > 1" class="field">
        <label for="cert-vault">Key Vault</label>
        <select id="cert-vault" v-model="vaultName">
          <option v-for="vault in vaults" :key="vault" :value="vault">{{ vault }}</option>
        </select>
        <HelpTip>Which Key Vault to issue this certificate into. The first one is this bot's own vault.</HelpTip>
      </div>

      <div class="field">
        <label>DNS names</label>
        <div v-for="(row, index) in dnsNameRows" :key="index" class="dns-name-row">
          <input
            type="text"
            v-model="row.prefix"
            placeholder="api"
            :aria-label="`DNS name ${index + 1} label`"
            class="dns-name-row__prefix"
          />
          <span class="dns-name-row__dot">.</span>
          <select v-model="row.domain" :aria-label="`DNS name ${index + 1} domain`" class="dns-name-row__domain">
            <option value="" disabled>Select domain…</option>
            <option v-for="zone in zoneOptions" :key="zone.zoneName" :value="zone.zoneName">{{ zone.zoneName }}</option>
            <option :value="CUSTOM_DOMAIN_SENTINEL">Other (type manually)…</option>
          </select>
          <input
            v-if="row.domain === CUSTOM_DOMAIN_SENTINEL"
            type="text"
            v-model="row.customDomain"
            placeholder="example.com"
            :aria-label="`DNS name ${index + 1} custom domain`"
            class="dns-name-row__custom"
          />
          <button
            v-if="dnsNameRows.length > 1"
            type="button"
            class="icon-only-button"
            title="Remove this name"
            @click="removeDnsNameRow(index)"
          >×</button>
        </div>
        <button type="button" class="link" @click="addDnsNameRow">+ Add another name</button>
        <HelpTip>
          Pick the domain and type just the label (e.g. "api"). Leave the label blank for the
          domain's apex, or use "*" for a wildcard. Add more rows for additional SAN names on the
          same certificate.
        </HelpTip>
      </div>

      <div class="field">
        <label for="cert-name">Certificate name</label>
        <input id="cert-name" type="text" v-model="certificateName" placeholder="my-app" @input="onCertificateNameInput" />
        <HelpTip>Auto-filled from the first DNS name (support.domain.se → support-domain-se, *.domain.se → wildcard-domain-se). Edit to override.</HelpTip>
      </div>

      <div class="field">
        <label for="cert-dns-provider">DNS provider</label>
        <select id="cert-dns-provider" v-model="dnsProviderName" @change="onDnsProviderInput">
          <option v-for="group in dnsZoneGroups" :key="group.dnsProviderName" :value="group.dnsProviderName">
            {{ group.dnsProviderName }}
          </option>
        </select>
        <HelpTip>Auto-selected from the first DNS name's domain when it matches a registered zone. Change it here to override.</HelpTip>
      </div>

      <button type="button" class="link advanced-toggle" @click="showAdvanced = !showAdvanced">
        {{ showAdvanced ? '▾' : '▸' }} Advanced settings
      </button>

      <div v-if="showAdvanced" class="advanced-section">
        <div v-if="acmeAccounts.length > 1" class="field">
          <label for="cert-acme-account">ACME account</label>
          <select id="cert-acme-account" v-model="acmeAccountId">
            <option v-for="account in acmeAccounts" :key="account.id" :value="account.id">
              {{ account.name || account.id }}{{ account.isDefault ? ' (default)' : '' }}
            </option>
          </select>
          <HelpTip>Which configured ACME account issues this certificate — e.g. pick the account matching the product (DV/OV, RSA/EC) you need.</HelpTip>
        </div>

        <div class="field">
          <label for="cert-key-type">Key type</label>
          <select id="cert-key-type" v-model="keyType">
            <option value="RSA">RSA</option>
            <option value="EC">EC (elliptic curve)</option>
          </select>
        </div>

        <div v-if="keyType === 'RSA'" class="field">
          <label for="cert-key-size">Key size</label>
          <select id="cert-key-size" v-model.number="keySize">
            <option :value="2048">2048</option>
            <option :value="3072">3072</option>
            <option :value="4096">4096</option>
          </select>
        </div>

        <div v-else class="field">
          <label for="cert-key-curve">Key curve</label>
          <select id="cert-key-curve" v-model="keyCurveName">
            <option value="P-256">P-256</option>
            <option value="P-384">P-384</option>
            <option value="P-521">P-521</option>
            <option value="P-256K">P-256K</option>
          </select>
        </div>

        <div class="field">
          <label><input type="checkbox" v-model="setUpAutomation" /> Set up automation for this certificate</label>
          <HelpTip>Automatically push this certificate to an Azure App Service site once it's issued, and on every renewal.</HelpTip>
        </div>

        <template v-if="setUpAutomation">
          <AutomationTargetFields v-model="automationFields" id-prefix="cert-automation" :certificate-dns-names="dnsNames" :certificate-name="certificateName" />

          <div class="field">
            <label><input type="checkbox" v-model="automationEnabled" /> Enabled</label>
            <HelpTip>Disabled automations stay registered but are skipped when a certificate is issued or renewed.</HelpTip>
          </div>
        </template>
      </div>

      <div class="modal-actions">
        <button type="button" class="secondary" @click="emit('cancel')">Cancel</button>
        <button type="button" :disabled="submitting" @click="submit">Issue certificate</button>
      </div>
    </div>
  </div>
</template>

<style scoped>
.dns-name-row {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  margin-bottom: var(--space-2);
}

.dns-name-row__prefix {
  width: auto !important;
  flex: 1 1 30%;
}

.dns-name-row__dot {
  color: var(--muted);
}

.dns-name-row__domain {
  width: auto !important;
  flex: 1 1 45%;
}

.dns-name-row__custom {
  width: auto !important;
  flex: 1 1 45%;
}
</style>
