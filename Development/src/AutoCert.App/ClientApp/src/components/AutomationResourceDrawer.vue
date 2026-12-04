<script setup lang="ts">
import { computed } from 'vue';
import { Pencil, Plus, RotateCw, SlidersHorizontal, Trash2, X } from 'lucide-vue-next';

import type { DistributionTargetItem } from '@/api/types';
import { canRedistribute, describeTargetUse, formatDateTime, getAutomationStatus, getGroupStatus, previewError, type AutomationGroup } from '@/utils/automation';

/**
 * One resource and every automation pushing a certificate to it — the "By resource" view's
 * drawer, mirroring EntraObjectDetailsDrawer's one-object-many-credentials layout. Each automation
 * is still its own registration with its own actions; "Add certificate" opens the add dialog with
 * this resource already filled in.
 */
const props = defineProps<{
  group: AutomationGroup | null;
  busyTargetId: string | null;
  running?: boolean;
}>();

const emit = defineEmits<{
  close: [];
  details: [target: DistributionTargetItem];
  edit: [target: DistributionTargetItem];
  delete: [target: DistributionTargetItem];
  redistribute: [target: DistributionTargetItem];
  addCertificate: [template: DistributionTargetItem];
}>();

function statusOf(target: DistributionTargetItem) {
  return props.running && props.busyTargetId === target.id ? { kind: 'running' as const, label: 'Running' } : getAutomationStatus(target);
}

const groupStatus = computed(() => (props.group ? getGroupStatus(props.group.targets.map(statusOf)) : null));
</script>

<template>
  <Teleport to="body">
    <div v-if="group" class="drawer-shell" role="dialog" aria-modal="true" aria-labelledby="automation-resource-heading">
      <button class="drawer-scrim" type="button" title="Close details" @click="emit('close')" />
      <aside class="drawer">
        <header class="drawer__header">
          <div>
            <div class="eyebrow">{{ group.label }}</div>
            <h2 id="automation-resource-heading">{{ group.resourceName || '—' }}</h2>
          </div>
          <button class="icon-only-button" type="button" title="Close details" @click="emit('close')">
            <X :size="18" aria-hidden="true" />
          </button>
        </header>

        <div class="drawer__status-line">
          <span class="badge" :class="groupStatus?.kind">
            <span class="badge__dot" aria-hidden="true" />
            {{ groupStatus?.label }}
          </span>
          <span>{{ group.targets.length }} {{ group.targets.length === 1 ? 'certificate' : 'certificates' }}</span>
        </div>

        <section class="detail-section">
          <h3>Resource</h3>
          <dl class="metadata-list">
            <div class="metadata-row">
              <dt>Subscription</dt>
              <dd><span class="metadata-value--mono">{{ group.subscriptionId || 'This bot’s own subscription' }}</span></dd>
            </div>
            <div class="metadata-row">
              <dt>Resource group</dt>
              <dd>{{ group.resourceGroup || '—' }}</dd>
            </div>
          </dl>
        </section>

        <section class="detail-section">
          <div class="row-actions" style="justify-content: space-between; align-items: center">
            <h3 style="margin: 0">Certificates</h3>
            <button class="icon-button" type="button" title="Push another certificate to this resource" @click="emit('addCertificate', group.targets[0])">
              <Plus :size="16" aria-hidden="true" />
              <span>Add certificate</span>
            </button>
          </div>

          <div v-for="target in group.targets" :key="target.id" class="metadata-list">
            <div class="metadata-row">
              <dt><span class="metadata-value--mono">{{ target.certificateName }}</span></dt>
              <dd>
                <span class="badge" :class="statusOf(target).kind">
                  <span class="badge__dot" aria-hidden="true" />
                  {{ statusOf(target).label }}
                </span>
              </dd>
            </div>
            <div v-if="describeTargetUse(target)" class="metadata-row">
              <dt>Used for</dt>
              <dd>{{ describeTargetUse(target) }}</dd>
            </div>
            <div class="metadata-row">
              <dt>Last run</dt>
              <dd>{{ formatDateTime(target.lastRunUtc) }}</dd>
            </div>
            <div v-if="statusOf(target).kind === 'failed' && target.lastError" class="error-detail">{{ previewError(target.lastError) }}</div>

            <div class="row-actions">
              <button class="icon-button" type="button" title="All settings and the full error for this automation" @click="emit('details', target)">
                <SlidersHorizontal :size="16" aria-hidden="true" />
                <span>Details</span>
              </button>
              <button
                v-if="canRedistribute(target)"
                class="icon-button"
                type="button"
                title="Re-push the currently issued certificate to this resource, without requesting a new one from the ACME CA."
                :disabled="busyTargetId === target.id"
                @click="emit('redistribute', target)"
              >
                <RotateCw :size="16" aria-hidden="true" />
                <span>Redistribute</span>
              </button>
              <button class="icon-button" type="button" :disabled="busyTargetId === target.id" @click="emit('edit', target)">
                <Pencil :size="16" aria-hidden="true" />
                <span>Edit</span>
              </button>
              <button class="icon-button" type="button" :disabled="busyTargetId === target.id" @click="emit('delete', target)">
                <Trash2 :size="16" aria-hidden="true" />
                <span>Delete</span>
              </button>
            </div>
          </div>
        </section>
      </aside>
    </div>
  </Teleport>
</template>
