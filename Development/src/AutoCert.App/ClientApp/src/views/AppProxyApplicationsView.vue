<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { createColumnHelper, FlexRender, getCoreRowModel, getSortedRowModel, useVueTable, type SortingState } from '@tanstack/vue-table';
import { ArrowDown, ArrowUp, ArrowUpDown, LoaderCircle, RefreshCw, Search, SearchX, ShieldCheck, ShieldOff, SlidersHorizontal } from 'lucide-vue-next';

import {
  addEntraCredentialTarget,
  ApiError,
  deleteEntraCredentialTarget,
  getAppProxyApplications,
  getEntraCredentialTargets,
  rotateEntraCredential,
  updateEntraCredentialTarget,
  waitForOperation,
} from '@/api/client';
import type { EntraAppProxyApplicationItem, EntraCredentialTargetItem } from '@/api/types';

import EntraCredentialTargetDialog from '@/components/EntraCredentialTargetDialog.vue';
import EntraObjectDetailsDrawer from '@/components/EntraObjectDetailsDrawer.vue';
import StatusPill from '@/components/StatusPill.vue';
import StatusSummaryBar from '@/components/StatusSummaryBar.vue';
import { formatDateTime, getCredentialKindLabel, getEntraRowStatus, getSoonestExpiry, isManaged, toSummaryTier } from '@/utils/entra';
import { useEntitySummary } from '@/composables/useEntitySummary';

const loading = ref(true);
const errorMessage = ref('');
const successMessage = ref('');

const appProxyApplications = ref<EntraAppProxyApplicationItem[]>([]);
const allTargets = ref<EntraCredentialTargetItem[]>([]);
const busyTargetId = ref<string | null>(null);
const rotateRunning = ref(false);
const showDialog = ref(false);
const editingTarget = ref<EntraCredentialTargetItem | null>(null);
const saving = ref(false);
const selectedObject = ref<EntraAppProxyApplicationItem | null>(null);
const query = ref('');
const sorting = ref<SortingState>([{ id: 'displayName', desc: false }]);

function targetsForObject(objectId: string): EntraCredentialTargetItem[] {
  return allTargets.value.filter((target) => target.objectId === objectId);
}

/** Whether a manual rotation is currently in flight for any of this row's targets. */
function isRowBusy(objectId: string): boolean {
  return rotateRunning.value && targetsForObject(objectId).some((target) => target.id === busyTargetId.value);
}

const { activeTier, counts, filtered: tierFilteredAppProxyApplications, setTier } = useEntitySummary(appProxyApplications, toSummaryTier, isManaged);

const filteredAppProxyApplications = computed(() => {
  const normalizedQuery = query.value.trim().toLowerCase();

  // Unlike the Entra ID Applications page, every object the backend
  // returns here is already an App Proxy (see GetAppProxyApplications.cs) — that's the whole
  // point of this page, so it's shown regardless of ownership/credential state instead of being
  // hidden behind the "owned or has credentials" filter those other pages use.
  if (!normalizedQuery) {
    return tierFilteredAppProxyApplications.value;
  }

  return tierFilteredAppProxyApplications.value.filter(
    (app) => app.displayName.toLowerCase().includes(normalizedQuery) || app.appId.toLowerCase().includes(normalizedQuery),
  );
});

const columnHelper = createColumnHelper<EntraAppProxyApplicationItem>();
const columns = [
  columnHelper.accessor('displayName', { header: 'Display name' }),
  columnHelper.accessor('appId', { header: 'Application (client) ID' }),
  columnHelper.accessor('tenantName', { header: 'Tenant' }),
  columnHelper.display({ id: 'kind', header: 'Object type', enableSorting: false }),
  columnHelper.display({ id: 'expires', header: 'Expires', enableSorting: false }),
  columnHelper.display({ id: 'ownership', header: 'Ownership', enableSorting: false }),
  columnHelper.display({ id: 'status', header: 'Status', enableSorting: false }),
  columnHelper.display({ id: 'actions', header: '', enableSorting: false }),
];

const table = useVueTable({
  get data() {
    return filteredAppProxyApplications.value;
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
    const [apps, targets] = await Promise.all([getAppProxyApplications(), getEntraCredentialTargets()]);
    appProxyApplications.value = apps;
    allTargets.value = targets;

    if (selectedObject.value) {
      selectedObject.value = apps.find((app) => app.objectId === selectedObject.value?.objectId) ?? null;
    }
  } catch (err) {
    errorMessage.value = err instanceof Error ? err.message : 'Could not load app proxy applications.';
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
        kind: selectedObject.value.kind,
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
  <StatusSummaryBar :counts="counts" :model-value="activeTier" :loading="loading && appProxyApplications.length === 0" @update:model-value="setTier" />

  <div class="page">
    <div class="page-header">
      <div>
        <h1>
          App Proxies
          <span class="beta-tag" title="Certificate rotation here uses Microsoft Graph's beta endpoint — onPremisesPublishing has no v1.0 equivalent.">Beta</span>
        </h1>
        <p class="subtitle">Entra ID applications published via Microsoft Entra application proxy.</p>
      </div>
    </div>

    <div v-if="errorMessage" class="status error">{{ errorMessage }}</div>
    <div v-if="successMessage" class="status success">{{ successMessage }}</div>

    <div class="panel">
      <div class="table-toolbar">
        <div>
          <h2 class="section-heading">App proxies</h2>
          <div class="section-meta">{{ filteredAppProxyApplications.length }} of {{ appProxyApplications.length }}</div>
        </div>
        <div class="table-toolbar__actions">
          <button class="icon-button" type="button" title="Refresh app proxies" :disabled="loading" @click="load">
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
              <td colspan="8">
                <div class="empty-state"><LoaderCircle class="spin" :size="22" aria-hidden="true" /> Loading app proxies…</div>
              </td>
            </tr>
            <tr v-else-if="table.getRowModel().rows.length === 0">
              <td colspan="8">
                <div class="empty-state">
                  <SearchX v-if="query" :size="24" aria-hidden="true" />
                  <div>{{ query ? 'No app proxies match your search.' : 'No app proxy applications found in this tenant.' }}</div>
                </div>
              </td>
            </tr>
            <tr v-for="row in table.getRowModel().rows" v-else :key="row.original.objectId" class="data-row" @click="selectedObject = row.original">
              <td>{{ row.original.displayName || '—' }}</td>
              <td><span class="metadata-value--mono">{{ row.original.appId }}</span></td>
              <td>{{ row.original.tenantName }}</td>
              <td><span class="badge waiting">{{ getCredentialKindLabel(row.original.kind) }}</span></td>
              <td>{{ formatDateTime(getSoonestExpiry(row.original)) }}</td>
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
      :kind="selectedObject.kind"
      :editing="editingTarget"
      restrict-to-app-proxy-certificate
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
