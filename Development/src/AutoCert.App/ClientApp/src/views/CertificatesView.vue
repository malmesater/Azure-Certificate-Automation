<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { createColumnHelper, FlexRender, getCoreRowModel, getSortedRowModel, useVueTable, type SortingState } from '@tanstack/vue-table';
import { ArrowDown, ArrowUp, ArrowUpDown, LoaderCircle, RefreshCw, Search, SearchX, SlidersHorizontal } from 'lucide-vue-next';

import {
  addCertificate,
  addDistributionTarget,
  ApiError,
  getCertificates,
  getDnsZones,
  getRenewals,
  getSettings,
  getVaults,
  renewCertificate,
  revokeCertificate,
  updateCertificateSettings,
  waitForOperation,
} from '@/api/client';
import type { AcmeAccountSummary, CallerCapabilities, CertificateItem, CertificatePolicyItem, CertificateRenewalItem, CertificateSettingsUpdateItem, DistributionTargetPolicyItem, DnsZoneGroup } from '@/api/types';
import { formatDate, isManaged, toSummaryTier } from '@/utils/certificates';
import { useEntitySummary } from '@/composables/useEntitySummary';

import AddCertificateDialog from '@/components/AddCertificateDialog.vue';
import CertificateDetailsDrawer from '@/components/CertificateDetailsDrawer.vue';
import EditCertificateSettingsDialog from '@/components/EditCertificateSettingsDialog.vue';
import RenewalStatusCell from '@/components/RenewalStatusCell.vue';
import StatusBadge from '@/components/StatusBadge.vue';
import StatusSummaryBar from '@/components/StatusSummaryBar.vue';

defineProps<{
  capabilities: CallerCapabilities;
}>();

const loading = ref(true);
const errorMessage = ref('');
const successMessage = ref('');

const certificates = ref<CertificateItem[]>([]);
const vaults = ref<string[]>([]);
const dnsZoneGroups = ref<DnsZoneGroup[]>([]);
const defaultKeyType = ref<'RSA' | 'EC'>('RSA');
const defaultKeySize = ref(2048);
const defaultKeyCurveName = ref('P-256');
const acmeAccounts = ref<AcmeAccountSummary[]>([]);
const renewalsByName = ref<Map<string, CertificateRenewalItem>>(new Map());
const busyCertificateName = ref<string | null>(null);
/** Certificate name currently being renewed via a manual "Renew" click — see RenewalStatusCell's `overrideRunning`. */
const renewingCertificateName = ref<string | null>(null);
const showAddDialog = ref(false);
const adding = ref(false);
const selectedCertificate = ref<CertificateItem | null>(null);
const editingSettingsCertificate = ref<CertificateItem | null>(null);
const savingSettings = ref(false);
const query = ref('');
const sorting = ref<SortingState>([{ id: 'expiresOn', desc: false }]);

// Keyed by vault+name, not name alone — two different vaults can have identically named
// certificates, and their renewal status must not collide.
function renewalKey(vaultName: string, certificateName: string): string {
  return `${vaultName}|${certificateName}`;
}

function renewalFor(certificate: CertificateItem): CertificateRenewalItem | null {
  return renewalsByName.value.get(renewalKey(certificate.vaultName, certificate.name)) ?? null;
}

const { activeTier, counts, filtered: tierFilteredCertificates, setTier } = useEntitySummary(
  certificates,
  (certificate) => toSummaryTier(certificate, renewalFor(certificate)),
  isManaged,
);

// The tier filter (from the summary bar) composes with — and is applied before — the existing
// text search, per docs/features/web-ui/ui-overhaul-plan.md §4.
const filteredCertificates = computed(() => {
  const normalizedQuery = query.value.trim().toLowerCase();

  if (!normalizedQuery) {
    return tierFilteredCertificates.value;
  }

  return tierFilteredCertificates.value.filter(
    (certificate) =>
      certificate.name.toLowerCase().includes(normalizedQuery) || certificate.dnsNames.some((dnsName) => dnsName.toLowerCase().includes(normalizedQuery)),
  );
});

const columnHelper = createColumnHelper<CertificateItem>();

// The Vault column only earns its place once there's more than one vault to distinguish — most
// deployments only ever have the home vault, and should see no new UI at all.
const columns = computed(() => [
  columnHelper.accessor('name', { header: 'Name' }),
  ...(vaults.value.length > 1 ? [columnHelper.accessor('vaultName', { header: 'Vault' })] : []),
  columnHelper.display({ id: 'dnsNames', header: 'DNS names', enableSorting: false }),
  columnHelper.display({ id: 'status', header: 'Status', enableSorting: false }),
  columnHelper.accessor('expiresOn', { header: 'Expires' }),
  columnHelper.accessor((certificate) => `${certificate.keyType ?? ''} ${certificate.keySize ?? certificate.keyCurveName ?? ''}`, { id: 'key', header: 'Key' }),
  columnHelper.display({ id: 'actions', header: '', enableSorting: false }),
]);

const table = useVueTable({
  get data() {
    return filteredCertificates.value;
  },
  get columns() {
    return columns.value;
  },
  state: {
    get sorting() {
      return sorting.value;
    },
  },
  onSortingChange: (updaterOrValue) => {
    sorting.value = typeof updaterOrValue === 'function' ? updaterOrValue(sorting.value) : updaterOrValue;
  },
  getCoreRowModel: getCoreRowModel(),
  getSortedRowModel: getSortedRowModel(),
});

function getSortIcon(sortDirection: false | 'asc' | 'desc') {
  if (sortDirection === 'asc') return ArrowUp;
  if (sortDirection === 'desc') return ArrowDown;
  return ArrowUpDown;
}

async function load() {
  loading.value = true;
  errorMessage.value = '';

  try {
    // getRenewals() is a pure front-end join against certificate rows — no backend change; if it
    // fails, degrade gracefully to an empty map so the Status column shows "Unknown" everywhere
    // rather than failing the whole page load. getSettings() requires the manage-settings role,
    // which an "issue certificate" user may not have — degrade to "custom lifetime off" rather
    // than failing the whole page for them.
    const [certs, zones, renewals, settings, vaultList] = await Promise.all([
      getCertificates(),
      getDnsZones(),
      getRenewals().catch(() => [] as CertificateRenewalItem[]),
      getSettings().catch(() => null),
      getVaults().catch(() => [] as string[]),
    ]);
    certificates.value = certs;
    dnsZoneGroups.value = zones;
    vaults.value = vaultList;
    renewalsByName.value = new Map(renewals.map((renewal) => [renewalKey(renewal.vaultName, renewal.certificateName), renewal]));
    defaultKeyType.value = settings?.current.acme.defaultKeyType || 'RSA';
    defaultKeySize.value = settings?.current.acme.defaultKeySize || 2048;
    defaultKeyCurveName.value = settings?.current.acme.defaultKeyCurveName || 'P-256';
    acmeAccounts.value = settings?.current.acme.accounts ?? [];

    if (selectedCertificate.value) {
      selectedCertificate.value = certs.find((certificate) => certificate.name === selectedCertificate.value?.name) ?? null;
    }
  } catch (err) {
    errorMessage.value = err instanceof Error ? err.message : 'Could not load certificates.';
  } finally {
    loading.value = false;
  }
}

async function handleAdd(policy: CertificatePolicyItem, automation: DistributionTargetPolicyItem | null) {
  // Synchronous, before any await — see AutomationView.handleSubmit.
  if (adding.value) {
    return;
  }

  adding.value = true;
  errorMessage.value = '';

  try {
    const location = await addCertificate(policy);
    showAddDialog.value = false;

    // Registered as soon as issuance starts, well before it completes — the issuance
    // orchestration picks up any enabled target for this certificate once the cert is ready,
    // so the automation is live for the very first issuance, not just future renewals.
    if (automation) {
      await addDistributionTarget(automation);
    }

    successMessage.value = `Issuing "${policy.certificateName}"…`;
    await waitForOperation(location);
    successMessage.value = `"${policy.certificateName}" issued successfully.`;
    await load();
  } catch (err) {
    errorMessage.value = err instanceof ApiError ? err.message : 'Failed to issue the certificate.';
  } finally {
    adding.value = false;
  }
}

async function handleRenew(certificate: CertificateItem) {
  busyCertificateName.value = certificate.name;
  renewingCertificateName.value = certificate.name;
  errorMessage.value = '';
  successMessage.value = '';

  try {
    const location = await renewCertificate(certificate.name);
    successMessage.value = `Renewing "${certificate.name}"…`;
    await waitForOperation(location);
    successMessage.value = `"${certificate.name}" renewed successfully.`;
    await load();
  } catch (err) {
    errorMessage.value = err instanceof ApiError ? err.message : 'Failed to renew the certificate.';
  } finally {
    busyCertificateName.value = null;
    renewingCertificateName.value = null;
  }
}

function openEditSettingsDialog(certificate: CertificateItem) {
  editingSettingsCertificate.value = certificate;
  selectedCertificate.value = null;
}

async function handleUpdateSettings(certificateName: string, update: CertificateSettingsUpdateItem) {
  savingSettings.value = true;
  errorMessage.value = '';
  successMessage.value = '';

  try {
    await updateCertificateSettings(certificateName, update);
    editingSettingsCertificate.value = null;
    successMessage.value = `Settings for "${certificateName}" updated.`;
    await load();
  } catch (err) {
    errorMessage.value = err instanceof ApiError ? err.message : 'Failed to update the certificate settings.';
  } finally {
    savingSettings.value = false;
  }
}

async function handleRevoke(certificate: CertificateItem) {
  if (!confirm(`Revoke "${certificate.name}"? This cannot be undone.`)) {
    return;
  }

  busyCertificateName.value = certificate.name;
  errorMessage.value = '';
  successMessage.value = '';

  try {
    await revokeCertificate(certificate.name);
    successMessage.value = `"${certificate.name}" revoked.`;
    selectedCertificate.value = null;
    await load();
  } catch (err) {
    errorMessage.value = err instanceof ApiError ? err.message : 'Failed to revoke the certificate.';
  } finally {
    busyCertificateName.value = null;
  }
}

onMounted(load);
</script>

<template>
  <StatusSummaryBar :counts="counts" :model-value="activeTier" :loading="loading && certificates.length === 0" @update:model-value="setTier" />

  <div class="page">
    <div class="page-header">
      <div>
        <h1>Certificates</h1>
        <p class="subtitle">Issue, renew, and revoke certificates managed by AutoCert.</p>
      </div>
      <div class="row-actions">
        <button v-if="capabilities.canIssueCertificate" @click="showAddDialog = true">Add certificate</button>
      </div>
    </div>

    <div v-if="errorMessage" class="status error">{{ errorMessage }}</div>
    <div v-if="successMessage" class="status success">{{ successMessage }}</div>

    <div class="panel">
      <div class="table-toolbar">
        <div>
          <h2 class="section-heading">Certificates</h2>
          <div class="section-meta">{{ filteredCertificates.length }} of {{ certificates.length }}</div>
        </div>
        <div class="table-toolbar__actions">
          <button class="icon-button" type="button" title="Refresh certificates" :disabled="loading" @click="load">
            <RefreshCw :class="{ spin: loading }" :size="16" aria-hidden="true" />
            <span>Refresh</span>
          </button>
        </div>
      </div>

      <div class="table-controls">
        <label class="search-field">
          <Search :size="15" aria-hidden="true" />
          <input v-model="query" type="search" placeholder="Search certificates or domains" />
        </label>
      </div>

      <div class="table-wrap">
        <table>
          <thead>
            <tr v-for="headerGroup in table.getHeaderGroups()" :key="headerGroup.id">
              <th v-for="header in headerGroup.headers" :key="header.id">
                <button v-if="!header.isPlaceholder && header.column.getCanSort()" class="table-sort-button" type="button" @click="header.column.getToggleSortingHandler()?.($event)">
                  <FlexRender :render="header.column.columnDef.header" :props="header.getContext()" />
                  <component :is="getSortIcon(header.column.getIsSorted())" :size="13" aria-hidden="true" />
                </button>
                <FlexRender v-else-if="!header.isPlaceholder" :render="header.column.columnDef.header" :props="header.getContext()" />
              </th>
            </tr>
          </thead>
          <tbody>
            <tr v-if="loading">
              <td :colspan="columns.length">
                <div class="empty-state"><LoaderCircle class="spin" :size="22" aria-hidden="true" /> Loading certificates…</div>
              </td>
            </tr>
            <tr v-else-if="table.getRowModel().rows.length === 0">
              <td :colspan="columns.length">
                <div class="empty-state">
                  <SearchX v-if="query" :size="24" aria-hidden="true" />
                  <div>{{ query ? 'No certificates match your search.' : 'No certificates yet. Click "Add certificate" to issue your first one.' }}</div>
                </div>
              </td>
            </tr>
            <tr v-for="row in table.getRowModel().rows" v-else :key="row.original.id" class="data-row" @click="selectedCertificate = row.original">
              <td>{{ row.original.name }}</td>
              <td v-if="vaults.length > 1">{{ row.original.vaultName }}</td>
              <td>
                <div class="dns-list">
                  <span v-for="dnsName in row.original.dnsNames.slice(0, 3)" :key="dnsName" class="dns-chip">{{ dnsName }}</span>
                  <span v-if="row.original.dnsNames.length > 3" class="dns-chip dns-chip--muted">+{{ row.original.dnsNames.length - 3 }}</span>
                </div>
              </td>
              <td>
                <RenewalStatusCell :renewal="renewalFor(row.original)" :override-running="renewingCertificateName === row.original.name" />
              </td>
              <td>
                <StatusBadge :certificate="row.original" />
                <span class="cell-subtext">{{ formatDate(row.original.expiresOn) }}</span>
              </td>
              <td>
                {{ row.original.keyType ?? '—' }}
                <span class="cell-subtext">{{ row.original.keySize ? `${row.original.keySize} bit` : (row.original.keyCurveName ?? '') }}</span>
              </td>
              <td class="row-actions-cell">
                <button class="row-action" type="button" title="Open certificate details" @click.stop="selectedCertificate = row.original">
                  <SlidersHorizontal :size="15" aria-hidden="true" />
                </button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <AddCertificateDialog
      v-if="showAddDialog"
      :vaults="vaults"
      :dns-zone-groups="dnsZoneGroups"
      :default-key-type="defaultKeyType"
      :default-key-size="defaultKeySize"
      :default-key-curve-name="defaultKeyCurveName"
      :acme-accounts="acmeAccounts"
      :submitting="adding"
      @submit="handleAdd"
      @cancel="showAddDialog = false"
    />

    <CertificateDetailsDrawer
      :certificate="selectedCertificate"
      :busy="busyCertificateName === selectedCertificate?.name"
      :capabilities="capabilities"
      @close="selectedCertificate = null"
      @renew="handleRenew"
      @revoke="handleRevoke"
      @edit-settings="openEditSettingsDialog"
    />

    <EditCertificateSettingsDialog
      v-if="editingSettingsCertificate"
      :certificate="editingSettingsCertificate"
      :dns-zone-groups="dnsZoneGroups"
      :acme-accounts="acmeAccounts"
      @submit="handleUpdateSettings"
      @cancel="editingSettingsCertificate = null"
    />

    <div v-if="adding || savingSettings" class="status success">Working…</div>
  </div>
</template>
