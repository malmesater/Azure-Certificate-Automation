<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { createColumnHelper, FlexRender, getCoreRowModel, getSortedRowModel, useVueTable, type SortingState } from '@tanstack/vue-table';
import { AlertTriangle, ArrowDown, ArrowUp, ArrowUpDown, CheckCircle2, CircleDashed, LoaderCircle, RefreshCw, Search, SearchX, SlidersHorizontal, XCircle } from 'lucide-vue-next';
import type { Component } from 'vue';

import {
  addDistributionTarget,
  ApiError,
  deleteDistributionTarget,
  getCertificates,
  getDistributionTargets,
  redistributeCertificate,
  updateDistributionTarget,
  waitForOperation,
} from '@/api/client';
import type { CertificateItem, DistributionTargetItem } from '@/api/types';
import {
  formatDateTime,
  getAutomationStatus,
  getGroupStatus,
  groupAutomationsByResource,
  isManaged,
  latestRun,
  previewError,
  toSummaryTier,
  type AutomationGroup,
  type AutomationStatus,
  type AutomationStatusKind,
} from '@/utils/automation';
import { getTargetTypeLabel } from '@/utils/targetTypes';
import { useEntitySummary } from '@/composables/useEntitySummary';

import AddDistributionTargetDialog from '@/components/AddDistributionTargetDialog.vue';
import AutomationDetailsDrawer from '@/components/AutomationDetailsDrawer.vue';
import AutomationResourceDrawer from '@/components/AutomationResourceDrawer.vue';
import StatusPill from '@/components/StatusPill.vue';
import StatusSummaryBar from '@/components/StatusSummaryBar.vue';

const loading = ref(true);
const errorMessage = ref('');
const successMessage = ref('');

const targets = ref<DistributionTargetItem[]>([]);
const certificates = ref<CertificateItem[]>([]);
const certificateNames = computed(() => certificates.value.map((certificate) => certificate.name));
const busyTargetId = ref<string | null>(null);
const redistributeRunning = ref(false);
const showDialog = ref(false);
const editingTarget = ref<DistributionTargetItem | null>(null);
const saving = ref(false);
const selectedTarget = ref<DistributionTargetItem | null>(null);
const selectedGroupKey = ref<string | null>(null);
const templateTarget = ref<DistributionTargetItem | null>(null);

// "By resource" (one row per resource, like the Entra pages' one row per application) or
// "By automation" (one row per certificate × resource, the original list). Remembered per browser.
type ViewMode = 'resource' | 'automation';
const VIEW_MODE_STORAGE_KEY = 'autocert.automation.viewMode';

function readViewMode(): ViewMode {
  try {
    return localStorage.getItem(VIEW_MODE_STORAGE_KEY) === 'automation' ? 'automation' : 'resource';
  } catch {
    return 'resource';
  }
}

const viewMode = ref<ViewMode>(readViewMode());

function setViewMode(mode: ViewMode) {
  viewMode.value = mode;
  try {
    localStorage.setItem(VIEW_MODE_STORAGE_KEY, mode);
  } catch {
    // Private window or blocked storage: the choice just isn't remembered.
  }
}
const query = ref('');
const sorting = ref<SortingState>([{ id: 'certificateName', desc: false }]);

const { activeTier, counts, filtered: tierFilteredTargets, setTier } = useEntitySummary(targets, toSummaryTier, isManaged);

const filteredTargets = computed(() => {
  const normalizedQuery = query.value.trim().toLowerCase();

  if (!normalizedQuery) {
    return tierFilteredTargets.value;
  }

  return tierFilteredTargets.value.filter(
    (target) => target.certificateName.toLowerCase().includes(normalizedQuery) || target.resourceName.toLowerCase().includes(normalizedQuery),
  );
});

// Grouped AFTER the tier filter and search, so a resource row only lists the automations that
// match — and the summary bar keeps counting automations, not resources.
const groups = computed(() =>
  groupAutomationsByResource(filteredTargets.value).sort(
    (a, b) => a.resourceName.localeCompare(b.resourceName) || a.resourceGroup.localeCompare(b.resourceGroup),
  ),
);

const selectedGroup = computed<AutomationGroup | null>(() => groups.value.find((group) => group.key === selectedGroupKey.value) ?? null);

const MAX_CERTIFICATES_SHOWN = 3;

const columnHelper = createColumnHelper<DistributionTargetItem>();
const columns = [
  columnHelper.accessor('certificateName', { header: 'Certificate' }),
  columnHelper.accessor('targetType', { header: 'Target type' }),
  columnHelper.display({ id: 'resource', header: 'Resource', enableSorting: false }),
  columnHelper.display({ id: 'status', header: 'Status', enableSorting: false }),
  columnHelper.accessor('lastRunUtc', { header: 'Last run' }),
  columnHelper.display({ id: 'actions', header: '', enableSorting: false }),
];

const table = useVueTable({
  get data() {
    return filteredTargets.value;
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

const AUTOMATION_KIND_ICON: Record<AutomationStatusKind, Component> = {
  valid: CheckCircle2,
  warning: AlertTriangle,
  failed: XCircle,
  waiting: CircleDashed,
  disabled: CircleDashed,
  running: LoaderCircle,
};

/**
 * The row-level status a target's `StatusPill` should render — overridden to "Running" while a
 * manual redistribute is in flight for that row, so the table doesn't keep showing a stale
 * failed/error state for the whole duration of the retry (only the drawer used to reflect this).
 */
function rowAutomationStatus(target: DistributionTargetItem): AutomationStatus {
  if (redistributeRunning.value && busyTargetId.value === target.id) {
    return { kind: 'running', label: 'Running' };
  }

  return getAutomationStatus(target);
}

function groupStatus(group: AutomationGroup): AutomationStatus {
  return getGroupStatus(group.targets.map(rowAutomationStatus));
}

/** A resource with a single certificate opens that automation's own drawer directly — nothing to choose between. */
function openGroup(group: AutomationGroup) {
  if (group.targets.length === 1) {
    selectedTarget.value = group.targets[0];
    return;
  }
  selectedGroupKey.value = group.key;
}

function openTargetFromGroup(target: DistributionTargetItem) {
  selectedGroupKey.value = null;
  selectedTarget.value = target;
}

function openAddToResource(template: DistributionTargetItem) {
  templateTarget.value = template;
  editingTarget.value = null;
  selectedGroupKey.value = null;
  showDialog.value = true;
}

/** Certificates already pushed to the resource being added to — the dialog defaults to one that isn't. */
const templateCertificateNames = computed(() => {
  const template = templateTarget.value;
  if (!template) return [];
  const [group] = groupAutomationsByResource([template]);
  return groupAutomationsByResource(targets.value)
    .find((candidate) => candidate.key === group.key)
    ?.targets.map((target) => target.certificateName) ?? [];
});

async function load() {
  loading.value = true;
  errorMessage.value = '';

  try {
    const [targetList, certificateList] = await Promise.all([getDistributionTargets(), getCertificates()]);
    targets.value = targetList;
    certificates.value = certificateList;

    if (selectedTarget.value) {
      selectedTarget.value = targetList.find((target) => target.id === selectedTarget.value?.id) ?? null;
    }
  } catch (err) {
    errorMessage.value = err instanceof Error ? err.message : 'Could not load automations.';
  } finally {
    loading.value = false;
  }
}

function openAddDialog() {
  editingTarget.value = null;
  templateTarget.value = null;
  showDialog.value = true;
}

function openEditDialog(target: DistributionTargetItem) {
  editingTarget.value = target;
  templateTarget.value = null;
  selectedGroupKey.value = null;
  showDialog.value = true;
  selectedTarget.value = null;
}

async function handleSubmit(payload: {
  vaultName?: string;
  certificateName: string;
  targetType: string;
  subscriptionId: string;
  resourceGroup: string;
  resourceName: string;
  parameters: Record<string, string>;
  owners: string[];
  scope: string;
  enabled: boolean;
}) {
  // Synchronous, before any await: a second click on "Add automation" lands here before the first
  // request has returned, and would otherwise register the same automation twice.
  if (saving.value) {
    return;
  }

  saving.value = true;
  errorMessage.value = '';

  try {
    if (editingTarget.value) {
      await updateDistributionTarget(editingTarget.value.certificateName, editingTarget.value.id, {
        subscriptionId: payload.subscriptionId,
        resourceGroup: payload.resourceGroup,
        resourceName: payload.resourceName,
        parameters: payload.parameters,
        owners: payload.owners,
        scope: payload.scope || null,
        enabled: payload.enabled,
      });
      successMessage.value = 'Automation updated. If the change affects what is pushed (resource, services or settings), it started pushing right away.';
    } else {
      await addDistributionTarget(payload);
      successMessage.value = 'Automation added. If the certificate already exists, it started pushing to this target right away.';
    }

    showDialog.value = false;
    await load();
  } catch (err) {
    errorMessage.value = err instanceof ApiError ? err.message : 'Failed to save the automation.';
  } finally {
    saving.value = false;
  }
}

async function handleDelete(target: DistributionTargetItem) {
  if (!confirm(`Remove the automation pushing "${target.certificateName}" to "${target.resourceName}"?`)) {
    return;
  }

  busyTargetId.value = target.id;
  errorMessage.value = '';
  successMessage.value = '';

  try {
    await deleteDistributionTarget(target.certificateName, target.id);
    successMessage.value = 'Automation removed.';
    selectedTarget.value = null;
    await load();
  } catch (err) {
    errorMessage.value = err instanceof ApiError ? err.message : 'Failed to remove the automation.';
  } finally {
    busyTargetId.value = null;
  }
}

async function handleRedistribute(target: DistributionTargetItem) {
   busyTargetId.value = target.id;
   redistributeRunning.value = true;
   errorMessage.value = '';
   successMessage.value = '';

   try {
     const location = await redistributeCertificate(target.certificateName);
     await waitForOperation(location);
     await load();

     // The operation completes even when a target fails — the outcome is per target, so report
     // what the targets actually ended up as instead of claiming success.
     const failed = targets.value.filter((item) => item.certificateName === target.certificateName && item.enabled && item.lastOutcome === 'Failed');

     if (failed.length > 0) {
       errorMessage.value = `"${target.certificateName}" could not be redistributed to ${failed.map((item) => item.resourceName).join(', ')}. See the automation's details for the error.`;
     } else {
       successMessage.value = `"${target.certificateName}" redistributed to its automation targets.`;
     }
   } catch (err) {
     errorMessage.value = err instanceof ApiError ? err.message : 'Failed to redistribute the certificate.';
   } finally {
     busyTargetId.value = null;
     redistributeRunning.value = false;
   }
}

onMounted(load);
</script>

<template>
  <StatusSummaryBar :counts="counts" :model-value="activeTier" :loading="loading && targets.length === 0" @update:model-value="setTier" />

  <div class="page">
    <div class="page-header">
      <div>
        <h1>Automation</h1>
        <p class="subtitle">Push renewed certificates to registered resources automatically.</p>
      </div>
      <div class="row-actions">
        <button @click="openAddDialog">Add automation</button>
      </div>
    </div>

    <div v-if="errorMessage" class="status error">{{ errorMessage }}</div>
    <div v-if="successMessage" class="status success">{{ successMessage }}</div>

    <div class="panel">
      <div class="table-toolbar">
        <div>
          <h2 class="section-heading">Automations</h2>
          <div class="section-meta">
            {{ filteredTargets.length }} of {{ targets.length }}<template v-if="viewMode === 'resource'"> · {{ groups.length }} {{ groups.length === 1 ? 'resource' : 'resources' }}</template>
          </div>
        </div>
        <div class="table-toolbar__actions">
          <div class="view-toggle" role="group" aria-label="Group automations">
            <button type="button" :class="{ 'is-active': viewMode === 'resource' }" :aria-pressed="viewMode === 'resource'" @click="setViewMode('resource')">By resource</button>
            <button type="button" :class="{ 'is-active': viewMode === 'automation' }" :aria-pressed="viewMode === 'automation'" @click="setViewMode('automation')">By automation</button>
          </div>
          <button class="icon-button" type="button" title="Refresh automations" :disabled="loading" @click="load">
            <RefreshCw :class="{ spin: loading }" :size="16" aria-hidden="true" />
            <span>Refresh</span>
          </button>
        </div>
      </div>

      <div class="table-controls">
        <label class="search-field">
          <Search :size="15" aria-hidden="true" />
          <input v-model="query" type="search" placeholder="Search by certificate or resource" />
        </label>
      </div>

      <div v-if="viewMode === 'resource'" class="table-wrap">
        <table>
          <thead>
            <tr>
              <th>Resource</th>
              <th>Target type</th>
              <th>Certificates</th>
              <th>Status</th>
              <th>Last run</th>
              <th />
            </tr>
          </thead>
          <tbody>
            <tr v-if="loading">
              <td colspan="6">
                <div class="empty-state"><LoaderCircle class="spin" :size="22" aria-hidden="true" /> Loading automations…</div>
              </td>
            </tr>
            <tr v-else-if="groups.length === 0">
              <td colspan="6">
                <div class="empty-state">
                  <SearchX v-if="query" :size="24" aria-hidden="true" />
                  <div>{{ query ? 'No automations match your search.' : 'No automations yet. Click "Add automation" to push a certificate to a resource.' }}</div>
                </div>
              </td>
            </tr>
            <tr v-for="group in groups" v-else :key="group.key" class="data-row" @click="openGroup(group)">
              <td>
                {{ group.resourceName || '—' }}
                <span v-if="group.resourceGroup" class="cell-subtext">{{ group.resourceGroup }}</span>
              </td>
              <td>{{ group.label }}</td>
              <td>
                {{ group.targets.slice(0, MAX_CERTIFICATES_SHOWN).map((target) => target.certificateName).join(', ') }}
                <span v-if="group.targets.length > MAX_CERTIFICATES_SHOWN" class="cell-subtext">+{{ group.targets.length - MAX_CERTIFICATES_SHOWN }} more</span>
              </td>
              <td>
                <StatusPill :tier="groupStatus(group).kind" :label="groupStatus(group).label" :icon="AUTOMATION_KIND_ICON[groupStatus(group).kind]" />
              </td>
              <td>{{ formatDateTime(latestRun(group.targets)) }}</td>
              <td class="row-actions-cell">
                <button class="row-action" type="button" title="Open resource details" @click.stop="openGroup(group)">
                  <SlidersHorizontal :size="15" aria-hidden="true" />
                </button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <div v-else class="table-wrap">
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
                <div class="empty-state"><LoaderCircle class="spin" :size="22" aria-hidden="true" /> Loading automations…</div>
              </td>
            </tr>
            <tr v-else-if="table.getRowModel().rows.length === 0">
              <td colspan="6">
                <div class="empty-state">
                  <SearchX v-if="query" :size="24" aria-hidden="true" />
                  <div>{{ query ? 'No automations match your search.' : 'No automations yet. Click "Add automation" to push a certificate to a resource.' }}</div>
                </div>
              </td>
            </tr>
            <tr v-for="row in table.getRowModel().rows" v-else :key="row.original.id" class="data-row" @click="selectedTarget = row.original">
              <td>{{ row.original.certificateName }}</td>
              <td>{{ getTargetTypeLabel(row.original.targetType) }}</td>
              <td>{{ [row.original.resourceGroup, row.original.resourceName].filter(Boolean).join(' / ') || '—' }}</td>
              <td>
                <StatusPill
                  :tier="rowAutomationStatus(row.original).kind"
                  :label="rowAutomationStatus(row.original).label"
                  :icon="AUTOMATION_KIND_ICON[rowAutomationStatus(row.original).kind]"
                />
                <span
                  v-if="rowAutomationStatus(row.original).kind === 'failed' && row.original.lastError"
                  class="cell-subtext"
                >{{ previewError(row.original.lastError) }}</span>
              </td>
              <td>{{ formatDateTime(row.original.lastRunUtc) }}</td>
              <td class="row-actions-cell">
                <button class="row-action" type="button" title="Open automation details" @click.stop="selectedTarget = row.original">
                  <SlidersHorizontal :size="15" aria-hidden="true" />
                </button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <AddDistributionTargetDialog
      v-if="showDialog"
      :certificate-names="certificateNames"
      :certificates="certificates"
      :editing="editingTarget"
      :template="templateTarget"
      :existing-certificate-names="templateCertificateNames"
      :saving="saving"
      @submit="handleSubmit"
      @cancel="showDialog = false"
    />

    <AutomationResourceDrawer
      :group="selectedGroup"
      :busy-target-id="busyTargetId"
      :running="redistributeRunning"
      @close="selectedGroupKey = null"
      @details="openTargetFromGroup"
      @edit="openEditDialog"
      @delete="handleDelete"
      @redistribute="handleRedistribute"
      @add-certificate="openAddToResource"
    />

    <AutomationDetailsDrawer
      :target="selectedTarget"
      :busy="busyTargetId === selectedTarget?.id"
      :running="redistributeRunning && busyTargetId === selectedTarget?.id"
      @close="selectedTarget = null"
      @edit="openEditDialog"
      @delete="handleDelete"
      @redistribute="handleRedistribute"
    />

    <div v-if="saving" class="status success">Working…</div>
  </div>
</template>
