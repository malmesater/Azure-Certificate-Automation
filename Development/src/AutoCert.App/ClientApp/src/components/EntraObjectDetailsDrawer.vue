<script setup lang="ts">
import { AlertTriangle, Building2, Copy, Fingerprint, KeyRound, Pencil, RotateCw, ShieldCheck, ShieldOff, Trash2, X } from 'lucide-vue-next';

import type { EntraAppRegistrationItem, EntraCredentialTargetItem } from '@/api/types';
import { formatDateTime, formatPendingRemovalDate, getEntraCredentialStatus } from '@/utils/entra';

const props = defineProps<{
   object: EntraAppRegistrationItem | null;
   targets: EntraCredentialTargetItem[];
   busyTargetId: string | null;
   running?: boolean;
}>();

const emit = defineEmits<{
  close: [];
  manageRotation: [];
  editTarget: [target: EntraCredentialTargetItem];
  deleteTarget: [target: EntraCredentialTargetItem];
  rotateTarget: [target: EntraCredentialTargetItem];
}>();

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
    <div v-if="object" class="drawer-shell" role="dialog" aria-modal="true" aria-labelledby="entra-object-details-heading">
      <button class="drawer-scrim" type="button" title="Close details" @click="emit('close')" />
      <aside class="drawer">
        <header class="drawer__header">
          <div>
            <div class="eyebrow">Entra ID object</div>
            <h2 id="entra-object-details-heading">{{ object.displayName || object.appId }}</h2>
          </div>
          <button class="icon-only-button" type="button" title="Close details" @click="emit('close')">
            <X :size="18" aria-hidden="true" />
          </button>
        </header>

        <div class="drawer__status-line">
          <span class="badge" :class="object.isOwnedByBot ? 'valid' : 'warning'">
            <component :is="object.isOwnedByBot ? ShieldCheck : ShieldOff" :size="14" aria-hidden="true" />
            {{ object.isOwnedByBot ? 'Managed' : 'Not Managed' }}
          </span>
        </div>

        <div v-if="!object.isOwnedByBot" class="drawer__hint">
          <AlertTriangle :size="15" aria-hidden="true" />
          Rotation will fail until this bot's identity is added as an Owner on this object in Entra ID — see
          docs/setup/entra-id/installation.md.
        </div>

        <section class="detail-section" aria-label="Entra ID object identifiers">
          <h3>Identifiers</h3>
          <div class="detail-grid">
            <div class="detail-item">
              <Building2 :size="17" aria-hidden="true" />
              <div>
                <span>Tenant</span>
                <strong>{{ object.tenantName }}{{ object.isSubTenant ? ' (sub-tenant)' : '' }}</strong>
              </div>
            </div>
            <div class="detail-item detail-item--wide">
              <Fingerprint :size="17" aria-hidden="true" />
              <div>
                <span>Object ID</span>
                <strong class="metadata-value--mono">{{ object.objectId }}</strong>
              </div>
              <button class="copy-button" type="button" title="Copy object ID" @click="copyToClipboard(object.objectId)">
                <Copy :size="15" aria-hidden="true" />
              </button>
            </div>
            <div class="detail-item detail-item--wide">
              <KeyRound :size="17" aria-hidden="true" />
              <div>
                <span>Application (client) ID</span>
                <strong class="metadata-value--mono">{{ object.appId }}</strong>
              </div>
              <button class="copy-button" type="button" title="Copy application ID" @click="copyToClipboard(object.appId)">
                <Copy :size="15" aria-hidden="true" />
              </button>
            </div>
          </div>
        </section>

        <section v-if="object.secrets.length > 0" class="detail-section">
          <h3>Client secrets</h3>
          <dl class="metadata-list">
            <div v-for="secret in object.secrets" :key="secret.keyId" class="metadata-row">
              <dt>{{ secret.displayName || secret.keyId }}</dt>
              <dd>Expires {{ formatDateTime(secret.endDateTime) }}</dd>
            </div>
          </dl>
        </section>

        <section v-if="object.certificates.length > 0" class="detail-section">
          <h3>Certificates</h3>
          <dl class="metadata-list">
            <div v-for="certificate in object.certificates" :key="certificate.keyId" class="metadata-row">
              <dt>{{ certificate.displayName || certificate.keyId }}</dt>
              <dd>Expires {{ formatDateTime(certificate.endDateTime) }}</dd>
            </div>
          </dl>
        </section>

        <section v-if="object.owners.length > 0" class="detail-section">
          <h3>Owners</h3>
          <dl class="metadata-list">
            <div v-for="owner in object.owners" :key="owner.id" class="metadata-row">
              <dt>{{ owner.displayName || owner.mail || owner.id }}</dt>
              <dd>{{ owner.displayName && owner.mail ? owner.mail : '' }}</dd>
            </div>
          </dl>
        </section>

        <div v-if="object.secrets.length === 0 && object.certificates.length === 0" class="drawer__hint">
          <AlertTriangle :size="15" aria-hidden="true" />
          This object has no secret or certificate yet. Add a rotation below and the bot will create and save the
          first one, either on the next daily sweep or immediately via "Rotate now".
        </div>

        <section class="detail-section">
          <div class="row-actions" style="justify-content: space-between; align-items: center">
            <h3 style="margin: 0">Managed rotations</h3>
            <button class="icon-button" type="button" @click="emit('manageRotation')">Add rotation</button>
          </div>

          <p v-if="targets.length === 0" class="help">This object isn't yet registered for automatic credential rotation.</p>

          <div v-for="target in targets" :key="target.id" class="metadata-list">
            <div class="metadata-row">
              <dt>{{ target.credentialType }}</dt>
              <dd>
                <span class="badge" :class="running && busyTargetId === target.id ? 'running' : getEntraCredentialStatus(target).kind">
                  <span class="badge__dot" aria-hidden="true" />
                  {{ running && busyTargetId === target.id ? 'Running' : getEntraCredentialStatus(target).label }}
                </span>
              </dd>
            </div>
            <div class="metadata-row">
              <dt>Rotate within</dt>
              <dd>{{ target.rotateWithinDays }} days</dd>
            </div>
            <div v-if="target.credentialType === 'Secret'" class="metadata-row">
              <dt>Secret lifetime</dt>
              <dd>{{ target.credentialLifetimeDays }} days</dd>
            </div>
            <div v-if="target.credentialType === 'Secret' && target.credentialNamePrefix" class="metadata-row">
              <dt>Secret name</dt>
              <dd><span class="metadata-value--mono">{{ target.credentialNamePrefix }}-{yyyy-MM-dd}</span></dd>
            </div>
            <div v-if="target.certificateName" class="metadata-row">
              <dt>Source certificate</dt>
              <dd><span class="metadata-value--mono">{{ target.certificateName }}</span></dd>
            </div>
            <div v-if="target.pendingRemovalKeyId" class="metadata-row">
              <dt>Previous secret</dt>
              <dd>removed automatically on {{ formatPendingRemovalDate(target.pendingRemovalExpiresAtUtc) }}</dd>
            </div>
            <div class="metadata-row">
              <dt>Last run</dt>
              <dd>{{ formatDateTime(target.lastRunUtc) }}</dd>
            </div>
            <div
              v-if="!(running && busyTargetId === target.id) && target.lastOutcome === 'Failed' && target.lastError"
              class="error-detail error-detail--with-copy"
            >
              <span>{{ target.lastError }}</span>
              <button
                class="copy-button"
                type="button"
                title="Copy full error message"
                @click="copyToClipboard(target.lastError!)"
              >
                <Copy :size="14" aria-hidden="true" />
              </button>
            </div>

            <div class="row-actions">
              <button
                class="icon-button"
                type="button"
                title="Rotate this credential now"
                :disabled="busyTargetId === target.id"
                @click="emit('rotateTarget', target)"
              >
                <RotateCw :size="16" aria-hidden="true" />
                <span>Rotate now</span>
              </button>
              <button class="icon-button" type="button" :disabled="busyTargetId === target.id" @click="emit('editTarget', target)">
                <Pencil :size="16" aria-hidden="true" />
                <span>Edit</span>
              </button>
              <button class="icon-button" type="button" :disabled="busyTargetId === target.id" @click="emit('deleteTarget', target)">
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
