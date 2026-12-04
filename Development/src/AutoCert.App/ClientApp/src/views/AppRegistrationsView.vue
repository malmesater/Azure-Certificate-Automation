<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { createColumnHelper, FlexRender, getCoreRowModel, getSortedRowModel, useVueTable, type SortingState } from '@tanstack/vue-table';
import { ArrowDown, ArrowUp, ArrowUpDown, LoaderCircle, RefreshCw, Search, SearchX, ShieldCheck, ShieldOff, SlidersHorizontal } from 'lucide-vue-next';

import {
  addEntraCredentialTarget,
  ApiError,
  deleteEntraCredentialTarget,
  getAppRegistrations,
  getEntraCredentialTargets,
  rotateEntraCredential,
  updateEntraCredentialTarget,
  waitForOperation,
} from '@/api/client';
import type { EntraAppRegistrationItem, EntraCredentialTargetItem } from '@/api/types';
import { getEntraRowStatus, isManaged, toSummaryTier } from '@/utils/entra';
import { useEntitySummary } from '@/composables/useEntitySummary';

import EntraCredentialTargetDialog from '@/components/EntraCredentialTargetDialog.vue';
import EntraObjectDetailsDrawer from '@/components/EntraObjectDetailsDrawer.vue';
import StatusPill from '@/components/StatusPill.vue';
import StatusSummaryBar from '@/components/StatusSummaryBar.vue';

const loading = ref(true);
const errorMessage = ref('');
const successMessage = ref('');

const appRegistrations = ref<EntraAppRegistrationItem[]>([]);
const allTargets = ref<EntraCredentialTargetItem[]>([]);
const busyTargetId = ref<string | null>(null);
const rotateRunning = ref(false);
const showDialog = ref(false);
const editingTarget = ref<EntraCredentialTargetItem | null>(null);
const saving = ref(false);
const selectedObject = ref<EntraAppRegistrationItem | null>(null);
const query = ref('');
const sorting = ref<SortingState>([{ id: 'displayName', desc: false }]);

function targetsForObject(objectId: string): EntraCredentialTargetItem[] {
  return allTargets.value.filter((target) => target.objectId === objectId);
}

/** Whether a manual rotation is currently in flight for any of this row's targets. */
function isRowBusy(objectId: string): boolean {
  return rotateRunning.value && targetsForObject(objectId).some((target) => target.id === busyTargetId.value);
}

// Nothing to rotate/expire on an app with no credentials at all — no point listing it, unless
// the bot manages it, in which case it's exactly the app that needs a first secret/certificate
// created for it. This pre-filter runs before the tier/summary classification so counts reflect
// what's actually shown.
const listableAppRegistrations = computed(() =>
  appRegistrations.value.filter((app) => app.isOwnedByBot || app.secrets.length > 0 || app.certificates.length > 0),
);

const {
  activeTier,
  counts,
  filtered: tierFilteredAppRegistrations,
  setTier,
} = useEntitySummary(listableAppRegistrations, toSummaryTier, isManaged);

const filteredAppRegistrations = computed(() => {
  const normalizedQuery = query.value.trim().toLowerCase();

  if (!normalizedQuery) {
    return tierFilteredAppRegistrations.value;
  }

  return tierFilteredAppRegistrations.value.filter(
    (app) => app.displayName.toLowerCase().includes(normalizedQuery) || app.appId.toLowerCase().includes(normalizedQuery),
  );
});

const columnHelper = createColumnHelper<EntraAppRegistrationItem>();
const columns = [
  columnHelper.accessor('displayName', { header: 'Display name' }),
  columnHelper.accessor('appId', { header: 'Application (client) ID' }),
  columnHelper.accessor('tenantName', { header: 'Tenant' }),
  columnHelper.display({ id: 'ownership', header: 'Ownership', enableSorting: false }),
  columnHelper.display({ id: 'status', header: 'Status', enableSorting: false }),
  columnHelper.display({ id: 'actions', header: '', enableSorting: false }),
];

const table = useVueTable({
  get data() {
    return filteredAppRegistrations.value;
  },
  columns,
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
    const [apps, targets] = await Promise.all([getAppRegistrations(), getEntraCredentialTargets()]);
    appRegistrations.value = apps;
    allTargets.value = targets;

    if (selectedObject.value) {
      selectedObject.value = apps.find((app) => app.objectId === selectedObject.value?.objectId) ?? null;
    }
  } catch (err) {
    errorMessage.value = err instanceof Error ? err.message : 'Could not load Entra ID applications.';
  } finally {
    loading.value = false;
  }
}

function openManageRotation() {
  editingTarget.value = null;
  showDialog.value = true;
}

function openEditDialog(target: EntraCredentialTargetItem) {
  editingTarget.value = target;
  showDialog.value = true;
}

async function handleSubmit(payload: {
  credentialType: 'Secret' | 'Certificate' | 'AppProxyCertificate';
  certificateName?: string;
  rotateWithinDays: number;
  credentialLifetimeDays: number;
  credentialNamePrefix: string;
  scope: string;
  enabled: boolean;
}) {
  if (!selectedObject.value) {
    return;
  }

  saving.value = true;
  errorMessage.value = '';

  try {
    if (editingTarget.value) {
      await updateEntraCredentialTarget(editingTarget.value.objectId, editingTarget.value.id, {
        rotateWithinDays: payload.rotateWithinDays,
        credentialLifetimeDays: payload.credentialLifetimeDays,
        credentialNamePrefix: payload.credentialNamePrefix || null,
        scope: payload.scope || null,
        enabled: payload.enabled,
      });
      successMessage.value = 'Rotation settings updated.';
    } else {
      await addEntraCredentialTarget({
        objectId: selectedObject.value.objectId,
        appId: selectedObject.value.appId,
        displayName: selectedObject.value.displayName,
        kind: 'AppRegistration',
        isSubTenant: selectedObject.value.isSubTenant,
        credentialType: payload.credentialType,
        certificateName: payload.certificateName,
        rotateWithinDays: payload.rotateWithinDays,
        credentialLifetimeDays: payload.credentialLifetimeDays,
        credentialNamePrefix: payload.credentialNamePrefix || null,
        scope: payload.scope || null,
        enabled: payload.enabled,
      });
      successMessage.value = 'Rotation registered.';
    }

    showDialog.value = false;
    await load();
  } catch (err) {
    errorMessage.value = err instanceof ApiError ? err.message : 'Failed to save the rotation registration.';
  } finally {
    saving.value = false;
  }
}

async function handleDelete(target: EntraCredentialTargetItem) {
  if (!confirm(`Stop managing rotation for "${target.displayName || target.appId}" (${target.credentialType})?`)) {
    return;
  }

  busyTargetId.value = target.id;
  errorMessage.value = '';
  successMessage.value = '';

  try {
    await deleteEntraCredentialTarget(target.objectId, target.id);
    successMessage.value = 'Rotation registration removed.';
    await load();
  } catch (err) {
    errorMessage.value = err instanceof ApiError ? err.message : 'Failed to remove the rotation registration.';
  } finally {
    busyTargetId.value = null;
  }
}

async function handleRotate(target: EntraCredentialTargetItem) {
   busyTargetId.value = target.id;
   rotateRunning.value = true;
   errorMessage.value = '';
   successMessage.value = '';

   try {
     const location = await rotateEntraCredential(target.objectId, target.id);
     await waitForOperation(location);
     successMessage.value = `Credential for "${target.displayName || target.appId}" rotated.`;
     await load();
   } catch (err) {
     errorMessage.value = err instanceof ApiError ? err.message : 'Failed to rotate the credential.';
   } finally {
     busyTargetId.value = null;
     rotateRunning.value = false;
   }
}

onMounted(load);
</script>

<template>
  <StatusSummaryBar :counts="counts" :model-value="activeTier" :loading="loading && appRegistrations.length === 0" @update:model-value="setTier" />

  <div class="page">
    <div class="page-header">
      <div>
        <h1>Entra ID Applications</h1>
        <p class="subtitle">Rotate client secrets and certificates on Entra ID application objects this bot owns.</p>
      </div>
    </div>

    <div v-if="errorMessage" class="status error">{{ errorMessage }}</div>
    <div v-if="successMessage" class="status success">{{ successMessage }}</div>

    <div class="panel">
      <div class="table-toolbar">
        <div>
          <h2 class="section-heading">Entra ID applications</h2>
          <div class="section-meta">{{ filteredAppRegistrations.length }} of {{ appRegistrations.length }}</div>
        </div>
        <div class="table-toolbar__actions">
          <button class="icon-button" type="button" title="Refresh Entra ID applications" :disabled="loading" @click="load">
            <RefreshCw :class="{ spin: loading }" :size="16" aria-hidden="true" />
            <span>Refresh</span>
          </button>
        </div>
      </div>

      <div class="table-controls">
        <label class="search-field">
          <Search :size="15" aria-hidden="true" />
          <input v-model="query" type="search" placeholder="Search by display name or application ID" />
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
              <td colspan="6">
                <div class="empty-state"><LoaderCircle class="spin" :size="22" aria-hidden="true" /> Loading Entra ID applications…</div>
              </td>
            </tr>
            <tr v-else-if="table.getRowModel().rows.length === 0">
              <td colspan="6">
                <div class="empty-state">
                  <SearchX v-if="query" :size="24" aria-hidden="true" />
                  <div>{{ query ? 'No Entra ID applications match your search.' : 'No Entra ID applications managed by AutoCertBot, or with a secret or certificate, were found in this tenant.' }}</div>
                </div>
              </td>
            </tr>
            <tr v-for="row in table.getRowModel().rows" v-else :key="row.original.objectId" class="data-row" @click="selectedObject = row.original">
              <td>{{ row.original.displayName || '—' }}</td>
              <td><span class="metadata-value--mono">{{ row.original.appId }}</span></td>
              <td>{{ row.original.tenantName }}</td>
              <td>
                <span class="badge" :class="row.original.isOwnedByBot ? 'valid' : 'warning'">
                  <component :is="row.original.isOwnedByBot ? ShieldCheck : ShieldOff" :size="14" aria-hidden="true" />
                  {{ row.original.isOwnedByBot ? 'Managed' : 'Not Managed' }}
                </span>
              </td>
              <td>
                <StatusPill
                  :tier="getEntraRowStatus(targetsForObject(row.original.objectId), isRowBusy(row.original.objectId)).kind"
                  :label="getEntraRowStatus(targetsForObject(row.original.objectId), isRowBusy(row.original.objectId)).label"
                />
              </td>
              <td class="row-actions-cell">
                <button class="row-action" type="button" title="Open details" @click.stop="selectedObject = row.original">
                  <SlidersHorizontal :size="15" aria-hidden="true" />
                </button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <EntraCredentialTargetDialog
      v-if="showDialog && selectedObject"
      :object-id="selectedObject.objectId"
      :app-id="selectedObject.appId"
      :display-name="selectedObject.displayName"
      kind="AppRegistration"
      :editing="editingTarget"
      @submit="handleSubmit"
      @cancel="showDialog = false"
    />

    <EntraObjectDetailsDrawer
      :object="selectedObject"
      :targets="selectedObject ? targetsForObject(selectedObject.objectId) : []"
      :busy-target-id="busyTargetId"
      :running="rotateRunning && busyTargetId !== null"
      @close="selectedObject = null"
      @manage-rotation="openManageRotation"
      @edit-target="openEditDialog"
      @delete-target="handleDelete"
      @rotate-target="handleRotate"
    />

    <div v-if="saving" class="status success">Working…</div>
  </div>
</template>
