<script setup lang="ts">
import { computed } from 'vue';
import { AlertTriangle, Pencil, RotateCw, Trash2, X } from 'lucide-vue-next';

import type { DistributionTargetItem } from '@/api/types';
import { canRedistribute, formatDateTime, getAutomationStatus } from '@/utils/automation';
import { getTargetTypeLabel } from '@/utils/targetTypes';

const props = defineProps<{
   target: DistributionTargetItem | null;
   busy: boolean;
   running?: boolean;
}>();

const emit = defineEmits<{
  close: [];
  edit: [target: DistributionTargetItem];
  delete: [target: DistributionTargetItem];
  redistribute: [target: DistributionTargetItem];
}>();

const status = computed(() => {
  if (!props.target) return null;
  if (props.running) return { kind: 'running', label: 'Running' };
  return getAutomationStatus(props.target);
});
</script>

<template>
  <Teleport to="body">
    <div v-if="target" class="drawer-shell" role="dialog" aria-modal="true" aria-labelledby="automation-details-heading">
      <button class="drawer-scrim" type="button" title="Close details" @click="emit('close')" />
      <aside class="drawer">
        <header class="drawer__header">
          <div>
            <div class="eyebrow">Automation</div>
            <h2 id="automation-details-heading">{{ target.certificateName }}</h2>
          </div>
          <button class="icon-only-button" type="button" title="Close details" @click="emit('close')">
            <X :size="18" aria-hidden="true" />
          </button>
        </header>

        <div class="drawer__status-line">
          <span class="badge" :class="status?.kind">
            <span class="badge__dot" aria-hidden="true" />
            {{ status?.label }}
          </span>
          <span>Last run {{ formatDateTime(target.lastRunUtc) }}</span>
        </div>

        <section class="detail-section">
          <h3>Settings</h3>
          <dl class="metadata-list">
            <div class="metadata-row">
              <dt>Target type</dt>
              <dd>{{ getTargetTypeLabel(target.targetType) }}</dd>
            </div>
            <div class="metadata-row">
              <dt>Subscription</dt>
              <dd><span class="metadata-value--mono">{{ target.subscriptionId || 'This bot’s own subscription' }}</span></dd>
            </div>
            <div class="metadata-row">
              <dt>Resource group</dt>
              <dd>{{ target.resourceGroup || '—' }}</dd>
            </div>
            <div class="metadata-row">
              <dt>Resource name</dt>
              <dd>{{ target.resourceName || '—' }}</dd>
            </div>
            <div v-for="[key, value] in Object.entries(target.parameters)" :key="key" class="metadata-row">
              <dt>{{ key }}</dt>
              <dd>{{ value || '—' }}</dd>
            </div>
            <div class="metadata-row">
              <dt>Enabled</dt>
              <dd>{{ target.enabled ? 'Yes' : 'No' }}</dd>
            </div>
          </dl>
        </section>

        <section class="detail-section">
          <h3>Status</h3>
          <dl class="metadata-list">
            <div class="metadata-row">
              <dt>Last outcome</dt>
              <dd>{{ running ? 'Running' : target.lastOutcome ?? 'Never run' }}</dd>
            </div>
            <div class="metadata-row">
              <dt>Last run</dt>
              <dd>{{ formatDateTime(target.lastRunUtc) }}</dd>
            </div>
            <div class="metadata-row">
              <dt>Created</dt>
              <dd>{{ formatDateTime(target.createdAtUtc) }}</dd>
            </div>
            <div class="metadata-row">
              <dt>Updated</dt>
              <dd>{{ formatDateTime(target.updatedAtUtc) }}</dd>
            </div>
          </dl>
          <!-- Not while a redistribute is in flight: the error belongs to the previous attempt. -->
          <div v-if="target.lastError && !running" class="error-detail">{{ target.lastError }}</div>
        </section>

        <section v-if="Object.keys(target.tags).length > 0" class="detail-section">
          <h3>Tags</h3>
          <dl class="metadata-list">
            <div v-for="[key, value] in Object.entries(target.tags)" :key="key" class="metadata-row">
              <dt>{{ key }}</dt>
              <dd>{{ value || '—' }}</dd>
            </div>
          </dl>
        </section>

        <section v-if="target.owners.length > 0" class="detail-section">
          <h3>Owners</h3>
          <dl class="metadata-list">
            <div v-for="owner in target.owners" :key="owner" class="metadata-row">
              <dt>Owner</dt>
              <dd>{{ owner }}</dd>
            </div>
          </dl>
        </section>

        <section v-if="target.scope" class="detail-section">
          <h3>Scope</h3>
          <dl class="metadata-list">
            <div class="metadata-row">
              <dt>Scope</dt>
              <dd>{{ target.scope }}</dd>
            </div>
          </dl>
        </section>

        <footer class="drawer__footer">
          <button
            v-if="canRedistribute(target)"
            class="icon-button"
            type="button"
            title="Re-push the currently issued certificate to this target, without requesting a new one from the ACME CA."
            :disabled="busy"
            @click="emit('redistribute', target)"
          >
            <RotateCw :size="16" aria-hidden="true" />
            <span>Redistribute</span>
          </button>
          <button class="icon-button" type="button" :disabled="busy" @click="emit('edit', target)">
            <Pencil :size="16" aria-hidden="true" />
            <span>Edit</span>
          </button>
          <button class="icon-button" type="button" :disabled="busy" @click="emit('delete', target)">
            <Trash2 :size="16" aria-hidden="true" />
            <span>Delete</span>
          </button>
        </footer>

        <div v-if="!target.enabled" class="drawer__hint">
          <AlertTriangle :size="15" aria-hidden="true" />
          This automation is disabled — it's skipped on every issuance and renewal.
        </div>
      </aside>
    </div>
  </Teleport>
</template>
