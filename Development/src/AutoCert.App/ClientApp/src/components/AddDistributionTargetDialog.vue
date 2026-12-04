<script setup lang="ts">
import { computed, ref, watch } from 'vue';

import HelpTip from '@/components/HelpTip.vue';
import type { CertificateItem, DistributionTargetItem } from '@/api/types';
import {
  buildAutomationParameters,
  findAutomationIssue,
  resolveAutomationTargetType,
  resolveResourceNameLabel,
} from '@/utils/automationTarget';
import {
  categoryOfTargetType,
  createDefaultAutomationFieldsState,
  decomposeVmServices,
  decomposeVmTargetType,
  isVmTargetType,
  type AutomationFieldsState,
} from '@/utils/targetTypes';

import AutomationTargetFields from '@/components/AutomationTargetFields.vue';
import EmailChipListInput from '@/components/EmailChipListInput.vue';
import ScopeSelectField from '@/components/ScopeSelectField.vue';

const props = defineProps<{
  certificateNames: string[];
  certificates: CertificateItem[];
  editing?: DistributionTargetItem | null;
  /**
   * Add mode only: an existing automation on the resource to add ANOTHER certificate to (the
   * "By resource" drawer's "Add certificate"). Its resource and shared settings are prefilled;
   * the per-certificate ones are left blank. Ignored when `editing` is set.
   */
  template?: DistributionTargetItem | null;
  /** Certificates already pushed to `template`'s resource — the certificate picker defaults to one that isn't. */
  existingCertificateNames?: string[];
  /** True while the parent is saving — the submit button is disabled so a second click can't register the automation twice. */
  saving?: boolean;
}>();

const emit = defineEmits<{
  submit: [
    payload: {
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
    },
  ];
  cancel: [];
}>();

function fieldsFromTarget(target: DistributionTargetItem | null | undefined): AutomationFieldsState {
  const fields = createDefaultAutomationFieldsState();

  if (!target) {
    return fields;
  }

  fields.targetTypeCategory = categoryOfTargetType(target.targetType);

  if (isVmTargetType(target.targetType)) {
    const decomposed = decomposeVmTargetType(target.targetType);
    fields.vmPlatform = decomposed.platform;
    fields.vmOs = decomposed.os;
    fields.vmServices = decomposeVmServices(target.targetType, target.parameters);
  }

  fields.subscriptionId = target.subscriptionId ?? '';
  fields.resourceGroup = target.resourceGroup ?? '';
  fields.resourceName = target.resourceName ?? '';
  fields.endpointName = target.parameters?.endpointName ?? '';
  fields.routeName = target.parameters?.routeName ?? '';
  fields.siteName = target.parameters?.siteName ?? '';
  fields.apacheServiceName = target.parameters?.['apache2.serviceName'] ?? '';
  fields.apacheCertPath = target.parameters?.['apache2.certPath'] ?? '';
  fields.apacheKeyPath = target.parameters?.['apache2.keyPath'] ?? '';
  fields.sslCertificateName = target.parameters?.sslCertificateName ?? '';
  fields.certificateSource = target.parameters?.certificateSource === 'pfx' ? 'pfx' : 'keyVaultReference';
  fields.hostName = target.parameters?.hostName ?? '';
  fields.hostnameType = (target.parameters?.hostnameType as AutomationFieldsState['hostnameType']) || 'Proxy';
  fields.identityClientId = target.parameters?.identityClientId ?? '';
  fields.defaultSslBinding = target.parameters?.defaultSslBinding === 'true';
  fields.negotiateClientCertificate = target.parameters?.negotiateClientCertificate === 'true';
  fields.environmentName = target.parameters?.environmentName ?? '';
  fields.environmentResourceGroup = target.parameters?.environmentResourceGroup ?? '';
  fields.containerAppsIdentity = target.parameters?.identity ?? '';
  fields.kubernetesNamespace = target.parameters?.namespace ?? '';
  fields.secretProviderClassName = target.parameters?.secretProviderClassName ?? '';
  fields.secretName = target.parameters?.secretName ?? '';

  return fields;
}

/**
 * The add-another-certificate prefill: same resource and resource-wide settings as `template`,
 * but everything that names THIS certificate on the resource cleared, so it can't silently reuse
 * the other certificate's SSL certificate name, hostname or Kubernetes object names.
 */
function fieldsFromTemplate(template: DistributionTargetItem): AutomationFieldsState {
  const fields = fieldsFromTarget(template);
  fields.sslCertificateName = '';
  fields.hostName = '';
  fields.secretProviderClassName = '';
  fields.secretName = '';
  fields.apacheCertPath = '';
  fields.apacheKeyPath = '';
  return fields;
}

const template = props.editing ? null : props.template ?? null;
const defaultCertificateName = props.certificateNames.find((name) => !props.existingCertificateNames?.includes(name)) ?? props.certificateNames[0] ?? '';

const certificateName = ref(props.editing?.certificateName ?? defaultCertificateName);
const fields = ref<AutomationFieldsState>(template ? fieldsFromTemplate(template) : fieldsFromTarget(props.editing));
const owners = ref<string[]>(props.editing?.owners ?? template?.owners ?? []);
const scope = ref(props.editing?.scope ?? template?.scope ?? '');
const enabled = ref(props.editing?.enabled ?? true);
const errorMessage = ref('');



const selectedCertificate = computed(() => props.certificates.find((certificate) => certificate.name === certificateName.value));
const certificateDnsNames = computed(() => selectedCertificate.value?.dnsNames ?? []);

const targetType = computed(() => resolveAutomationTargetType(fields.value));
const resourceNameLabel = computed(() => resolveResourceNameLabel(fields.value));

watch(
  () => props.editing,
  (target) => {
    certificateName.value = target?.certificateName ?? props.certificateNames[0] ?? '';
    fields.value = fieldsFromTarget(target);
    owners.value = target?.owners ?? [];
    scope.value = target?.scope ?? '';
    enabled.value = target?.enabled ?? true;
  },
);

function submit() {
  if (props.saving) {
    return;
  }

  errorMessage.value = '';

  if (!certificateName.value.trim()) {
    errorMessage.value = 'Certificate is required.';
    return;
  }

  const issue = findAutomationIssue(fields.value);

  if (issue) {
    errorMessage.value = issue.kind === 'resourceName'
      ? `${resourceNameLabel.value} is required.`
      : issue.text.charAt(0).toUpperCase() + issue.text.slice(1);
    return;
  }

  emit('submit', {
    // Only meaningful for a NEW registration — editing an existing target keeps its own vault
    // (immutable, like certificateName/targetType), so this is ignored by the update path.
    vaultName: selectedCertificate.value?.vaultName,
    certificateName: certificateName.value.trim(),
    targetType: targetType.value,
    subscriptionId: fields.value.subscriptionId.trim(),
    resourceGroup: fields.value.resourceGroup.trim(),
    resourceName: fields.value.resourceName.trim(),
    parameters: buildAutomationParameters(fields.value),
    owners: owners.value,
    scope: scope.value.trim(),
    enabled: enabled.value,
  });
}
</script>
<template>
  <div class="modal-backdrop" @click.self="emit('cancel')">
    <div class="modal">
      <h2>{{ editing ? 'Edit automation' : template ? `Add certificate to ${template.resourceName}` : 'Add automation' }}</h2>

      <div v-if="errorMessage" class="status error">{{ errorMessage }}</div>

      <div class="field">
        <label for="target-certificate">Certificate</label>
        <select id="target-certificate" v-model="certificateName" :disabled="Boolean(editing)">
          <option v-for="name in certificateNames" :key="name" :value="name">{{ name }}</option>
        </select>
      </div>

      <AutomationTargetFields v-model="fields" id-prefix="target" :disable-type-fields="Boolean(editing)" :certificate-dns-names="certificateDnsNames" :certificate-name="certificateName" />

      <div class="field">
        <label for="target-owners">Owners (optional)</label>
        <EmailChipListInput id="target-owners" v-model="owners" placeholder="owner@yourdomain.com" />
        <HelpTip>The people or team responsible for this automation. Type an address and press Enter (or paste a comma-separated list).</HelpTip>
      </div>

      <ScopeSelectField id="target-scope" v-model="scope" subject="automation" />

      <div class="field">
        <label><input type="checkbox" v-model="enabled" /> Enabled</label>
        <HelpTip>Disabled automations stay registered but are skipped when a certificate is issued or renewed.</HelpTip>
      </div>

      <div class="modal-actions">
        <button type="button" class="secondary" @click="emit('cancel')">Cancel</button>
        <button type="button" :disabled="saving" @click="submit">{{ editing ? 'Save changes' : 'Add automation' }}</button>
      </div>
    </div>
  </div>
</template>
