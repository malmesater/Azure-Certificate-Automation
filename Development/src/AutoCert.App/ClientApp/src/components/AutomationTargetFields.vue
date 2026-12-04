<script lang="ts">
import type { AzureResourceItem as CachedAzureResourceItem } from '@/api/types';

// Module scope (not <script setup>), so it's shared across every instance of this component for
// the page's lifetime: switching type back and forth or reopening the dialog doesn't re-query ARM.
// A failed load is evicted so the next attempt retries; a page reload starts fresh.
const resourceCache = new Map<string, Promise<CachedAzureResourceItem[]>>();
</script>

<script setup lang="ts">
import { computed, ref, watch } from 'vue';

import { getAzureResources } from '@/api/client';
import HelpTip from '@/components/HelpTip.vue';
import type { AzureResourceItem } from '@/api/types';
import {
  TOP_LEVEL_TARGET_TYPE_OPTIONS,
  serviceOptionsForOs,
  type AutomationFieldsState,
} from '@/utils/targetTypes';

/**
 * The target-type/resource field set shared by "Add certificate → set up automation"
 * (`AddCertificateDialog.vue`) and "Automation → Add/Edit automation"
 * (`AddDistributionTargetDialog.vue`). Extracted so both forms render identically and can't
 * drift apart again — see docs/features/web-ui/ui-overhaul-plan.md and the follow-up UI polish
 * plan for why this existed as two hand-written copies before.
 */
const model = defineModel<AutomationFieldsState>({ required: true });

const props = defineProps<{
  /** Disable target-type/VM selects — used when editing an existing automation (immutable). */
  disableTypeFields?: boolean;
  idPrefix: string;
  /** The DNS names of the certificate this automation targets, used to populate the IIS hostname dropdown. */
  certificateDnsNames?: string[];
  /** The certificate this automation targets, used only to show the real default paths in the Apache field placeholders. */
  certificateName?: string;
}>();

const targetTypeOptions = TOP_LEVEL_TARGET_TYPE_OPTIONS;

const isVirtualMachine = computed(() => model.value.targetTypeCategory === 'virtual-machine');
const isFrontDoor = computed(() => model.value.targetTypeCategory === 'front-door');
const isAppGateway = computed(() => model.value.targetTypeCategory === 'app-gateway');
const isApiManagement = computed(() => model.value.targetTypeCategory === 'api-management');
const isContainerApps = computed(() => model.value.targetTypeCategory === 'container-apps');
const isAks = computed(() => model.value.targetTypeCategory === 'aks');
const isWindowsVm = computed(() => isVirtualMachine.value && model.value.vmOs === 'windows');

/** IIS/Apache2/Remote Desktop Gateway on Windows, Nginx/Apache2 on Linux — the checkbox list is the same control either way. */
const vmServiceOptions = computed(() => serviceOptionsForOs(model.value.vmOs));

// Shown as placeholders rather than pre-filled values: an empty field means "use the backend's
// default", and pre-filling would turn every target into an explicit override that then wouldn't
// follow if the default ever moves. Mirrors WindowsServices.DefaultApacheCertPath/KeyPath.
const apacheCertPathPlaceholder = computed(() => `C:\\ProgramData\\AutoCert\\apache2\\${props.certificateName || '<certificate>'}\\fullchain.pem`);
const apacheKeyPathPlaceholder = computed(() => `C:\\ProgramData\\AutoCert\\apache2\\${props.certificateName || '<certificate>'}\\privkey.pem`);

const resourceNameLabel = computed(() => {
  if (isFrontDoor.value) return 'Profile name';
  if (isAppGateway.value) return 'Application Gateway name';
  if (isApiManagement.value) return 'API Management service name';
  if (isContainerApps.value) return 'Container App name';
  if (isAks.value) return 'AKS cluster name';
  if (isVirtualMachine.value) return model.value.vmPlatform === 'arc' ? 'Machine name' : 'Virtual machine name';
  return 'Site name';
});

const resourceNamePlaceholder = computed(() => {
  if (isFrontDoor.value) return 'my-profile';
  if (isAppGateway.value) return 'my-appgw';
  if (isApiManagement.value) return 'my-apim';
  if (isContainerApps.value) return 'my-container-app';
  if (isAks.value) return 'my-cluster';
  if (isVirtualMachine.value) return 'web01';
  return 'my-app';
});

function fieldId(name: string): string {
  return `${props.idPrefix}-${name}`;
}

// Resource pick-list: the backend lists the resources of this type the bot's own identity can
// see — exactly what it is able to distribute to — so subscription/resource group/name don't have
// to be typed by hand. The list is always the primary control; typing is a deliberate opt-in via
// the "Enter manually" link, never switched to automatically.
const resources = ref<AzureResourceItem[]>([]);
const resourcesLoading = ref(false);
const resourcesError = ref('');
const manualEntry = ref(false);

function sameText(a: string, b: string): boolean {
  return a.localeCompare(b, undefined, { sensitivity: 'accent' }) === 0;
}

function matchesModel(resource: AzureResourceItem): boolean {
  const { subscriptionId, resourceGroup, resourceName } = model.value;
  return sameText(resource.name, resourceName)
    && sameText(resource.resourceGroup, resourceGroup)
    // A blank subscription means "this bot's own subscription", which the list doesn't flag — accept any.
    && (!subscriptionId || sameText(resource.subscriptionId, subscriptionId));
}

/** Select value standing for an existing automation's resource that isn't in the list (e.g. its role was granted outside the deployment, or it was entered manually). */
const CURRENT_UNLISTED = '__current__';

const currentUnlisted = computed(() => Boolean(model.value.resourceName) && !resources.value.some(matchesModel));

const currentUnlistedLabel = computed(() => {
  const { resourceName, resourceGroup } = model.value;
  return `${resourceName}${resourceGroup ? ` (${resourceGroup})` : ''} — current, not in the list`;
});

const selectedResourceId = computed({
  get: () => (currentUnlisted.value ? CURRENT_UNLISTED : resources.value.find(matchesModel)?.id ?? ''),
  set: (id: string) => {
    const resource = resources.value.find((item) => item.id === id);
    if (!resource) return;
    model.value.subscriptionId = resource.subscriptionId;
    model.value.resourceGroup = resource.resourceGroup;
    model.value.resourceName = resource.name;
  },
});

/** Only worth the extra text when the list actually spans more than one subscription. */
const showSubscription = computed(() => new Set(resources.value.map((item) => item.subscriptionId)).size > 1);

function resourceLabel(resource: AzureResourceItem): string {
  const subscription = showSubscription.value ? ` · ${resource.subscriptionName || resource.subscriptionId}` : '';
  return `${resource.name} (${resource.resourceGroup}${subscription})`;
}

function currentPlatform(): string | undefined {
  return isVirtualMachine.value ? model.value.vmPlatform : undefined;
}

function currentKey(): string {
  return `${model.value.targetTypeCategory}|${currentPlatform() ?? ''}`;
}

let initialLoad = true;

async function loadResources(): Promise<void> {
  const key = currentKey();

  let pending = resourceCache.get(key);
  if (!pending) {
    pending = getAzureResources(model.value.targetTypeCategory, currentPlatform());
    resourceCache.set(key, pending);
  }

  resourcesLoading.value = true;
  resourcesError.value = '';
  try {
    const items = await pending;
    // Ignore a response for a type the user has already switched away from.
    if (key !== currentKey()) return;
    resources.value = items;
    // Switched target type: a resource picked for the previous type means nothing here. On the
    // first load the values belong to the automation being edited, so they're kept (and shown
    // as the "current" entry if they aren't listed).
    if (!initialLoad && !manualEntry.value && !items.some(matchesModel)) {
      model.value.subscriptionId = '';
      model.value.resourceGroup = '';
      model.value.resourceName = '';
    }
    initialLoad = false;
  } catch (error) {
    resourceCache.delete(key);
    resources.value = [];
    resourcesError.value = error instanceof Error ? error.message : String(error);
    initialLoad = false;
  } finally {
    resourcesLoading.value = false;
  }
}

watch(() => [model.value.targetTypeCategory, model.value.vmPlatform], loadResources, { immediate: true });
</script>

<template>
  <div class="field">
    <label :for="fieldId('target-type')">Target type</label>
    <select :id="fieldId('target-type')" v-model="model.targetTypeCategory" :disabled="Boolean(disableTypeFields)">
      <option v-for="option in targetTypeOptions" :key="option.value" :value="option.value">{{ option.label }}</option>
    </select>
  </div>

  <template v-if="isVirtualMachine">
    <div class="field">
      <label :for="fieldId('vm-platform')">Platform</label>
      <select :id="fieldId('vm-platform')" v-model="model.vmPlatform" :disabled="Boolean(disableTypeFields)">
        <option value="azure">Azure (native virtual machine)</option>
        <option value="arc">Azure Arc</option>
      </select>
    </div>

    <div class="field">
      <label :for="fieldId('vm-os')">Operating system</label>
      <select :id="fieldId('vm-os')" v-model="model.vmOs" :disabled="Boolean(disableTypeFields)">
        <option value="windows">Windows</option>
        <option value="linux">Linux</option>
      </select>
    </div>

  </template>

  <template v-if="manualEntry">
    <div class="field">
      <label :for="fieldId('subscription')">Subscription ID</label>
      <input :id="fieldId('subscription')" type="text" v-model="model.subscriptionId" placeholder="00000000-0000-0000-0000-000000000000" />
      <HelpTip>Leave blank to use this bot's own subscription.</HelpTip>
    </div>

    <div class="field">
      <label :for="fieldId('resource-group')">Resource group</label>
      <input :id="fieldId('resource-group')" type="text" v-model="model.resourceGroup" placeholder="rg-sites" />
    </div>
  </template>

  <div class="field">
    <label :for="fieldId('resource-name')">{{ resourceNameLabel }}</label>
    <template v-if="!manualEntry">
      <select
        :id="fieldId('resource-name')"
        v-model="selectedResourceId"
        :disabled="resourcesLoading || (resources.length === 0 && !currentUnlisted)"
      >
        <option v-if="resourcesLoading" value="" disabled>Loading resources…</option>
        <option v-else-if="resourcesError" value="" disabled>Couldn't load resources</option>
        <option v-else-if="resources.length === 0" value="" disabled>No resources available</option>
        <option v-else value="" disabled>Select a resource</option>
        <option v-if="currentUnlisted" :value="CURRENT_UNLISTED">{{ currentUnlistedLabel }}</option>
        <option v-for="resource in resources" :key="resource.id" :value="resource.id">{{ resourceLabel(resource) }}</option>
      </select>
      <p class="help">
        <template v-if="resourcesError">Couldn't list resources: {{ resourcesError }}.</template>
        <template v-else-if="!resourcesLoading && resources.length === 0">
          This bot hasn't been granted access to any resource of this type yet — see the target's access guide.
        </template>
        <template v-else>Only resources this bot has been granted access to are listed.</template>
        <button type="button" class="link" @click="manualEntry = true">Enter manually</button>
      </p>
    </template>
    <template v-else>
      <input :id="fieldId('resource-name')" type="text" v-model="model.resourceName" :placeholder="resourceNamePlaceholder" />
      <p class="help">
        <button type="button" class="link" @click="manualEntry = false">Pick from the list instead</button>
      </p>
    </template>
    <HelpTip v-if="isFrontDoor">
      If the certificate's domain(s) aren't already a custom domain on this profile, the automation tries to
      bind them automatically (except zone apex/root domains and wildcards, which always need a manual bind).
      The profile also needs "CDN Profile Contributor" granted via
      <code>deploy/settings/default.settings.json</code>'s <code>frontDoorProfiles</code> — see <code>docs/setup/azure-front-doors/access.md</code>.
    </HelpTip>
    <HelpTip v-else-if="isAppGateway && model.certificateSource === 'pfx'">
      The certificate is embedded directly into the gateway — no gateway-side managed identity or Key
      Vault RBAC grant is needed. An HTTPS listener referencing the SSL certificate below should already
      exist on the gateway.
    </HelpTip>
    <HelpTip v-else-if="isAppGateway">
      The gateway needs a user-assigned managed identity attached with "Key Vault Secrets User" granted on
      the certificate's Key Vault — attach the identity yourself, then set its name as identityName in
      appgw.settings.json and redeploy to have the Key Vault role granted automatically. An HTTPS listener referencing
      the SSL certificate below should already exist on the gateway.
    </HelpTip>
    <HelpTip v-else-if="isApiManagement && model.certificateSource === 'pfx'">
      The certificate is embedded directly into the hostname configuration — no service-side managed
      identity or Key Vault RBAC grant is needed. Unlike the Key Vault reference source, this re-applies
      the certificate on <strong>every</strong> rotation, which is a service infrastructure change API
      Management can take up to ~80 minutes to apply (during which no other infrastructure change, like
      scaling, can be made — API/product/policy configuration is unaffected and the gateway keeps serving
      traffic throughout).
    </HelpTip>
    <HelpTip v-else-if="isApiManagement">
      The service needs a system- or user-assigned managed identity with "Key Vault Secrets User" on the
      certificate's Key Vault. Enable the identity yourself, then set <code>keyVaultIdentity: "system"</code>
      (or <code>identityName</code>) and, for a dedicated vault, <code>keyVaults</code> on its entry in
      apim.settings.json and redeploy to have that role granted automatically. Once linked, API Management syncs new certificate versions on its own (documented as
      up to 1-2 days) without any infrastructure-locking update from the bot — routine rotations, run ~30
      days before expiry, complete well within that window with no service impact.
    </HelpTip>
    <HelpTip v-else-if="isContainerApps && model.certificateSource === 'pfx'">
      The certificate is embedded directly into the Managed Environment certificate resource — no
      environment-side managed identity or Key Vault RBAC grant is needed, but it re-uploads on
      <strong>every</strong> rotation instead of just the first bind.
    </HelpTip>
    <HelpTip v-else-if="isContainerApps">
      The Managed Environment needs a system- or user-assigned managed identity with "Key Vault
      Secrets User" on the certificate's Key Vault. Enable the identity yourself, then set
      <code>keyVaultIdentity: "system"</code> (or <code>identityName</code>) and, for a dedicated vault,
      <code>keyVaults</code> on the app's entry in containerapps.settings.json and redeploy to have that
      role granted automatically. If the certificate's domain(s) aren't already a custom domain on this app,
      the automation tries to bind them automatically (except zone apex/root domains and
      wildcards, which always need a manual bind).
    </HelpTip>
    <HelpTip v-else-if="isAks">
      This bot never touches the TLS private key or the Kubernetes Secret directly — it only keeps
      a <code>SecretProviderClass</code> pointed at the right Key Vault certificate; the Secrets
      Store CSI Driver (running in-cluster) does the actual sync on its own schedule. The cluster
      needs managed Microsoft Entra ID integration <strong>and</strong> Azure RBAC for Kubernetes
      Authorization enabled, plus a workload identity federated with a ServiceAccount in the target
      namespace — set up by you. Name that identity as <code>identityName</code> (and any dedicated
      vault in <code>keyVaults</code>) in aks.settings.json and redeploy to have its Key Vault access
      granted automatically.
    </HelpTip>
    <HelpTip v-else-if="isVirtualMachine && model.vmPlatform === 'arc'">
      There's no DNS auto-bind here — the bot deploys and runs an install script on the machine directly
      (no manual script copy needed), refreshed on every push. The machine needs two RBAC grants
      configured via <code>deploy/settings/default.settings.json</code>'s <code>arcMachines</code> — see
      <code>docs/setup/README.md</code> and <code>docs/features/distribution/README.md</code>. Linux and Windows Arc
      machines share the same <code>arcMachines</code> array.
    </HelpTip>
    <HelpTip v-else-if="isVirtualMachine && model.vmPlatform === 'azure'">
      There's no DNS auto-bind here — the bot runs an install script on the VM directly via Azure's
      Run Command, refreshed on every push. The VM needs a managed identity; its <code>principalId</code>
      in vm.settings.json gets read access to the bot's Key Vault automatically, plus any dedicated vault
      listed in that entry's <code>keyVaults</code>.
    </HelpTip>
    <HelpTip v-else>
      If the certificate's domain(s) aren't already bound to this site, the automation tries to bind them
      automatically (except zone apex/root domains and wildcards, which always need a manual bind). The
      site's resource group also needs "Website Contributor" granted via
      <code>deploy/settings/default.settings.json</code>'s <code>appServiceSites</code> — see <code>docs/setup/app-services/access.md</code>.
    </HelpTip>
  </div>

  <template v-if="isFrontDoor">
    <div class="field">
      <label :for="fieldId('endpoint-name')">Endpoint name</label>
      <input :id="fieldId('endpoint-name')" type="text" v-model="model.endpointName" placeholder="my-endpoint" />
    </div>

    <div class="field">
      <label :for="fieldId('route-name')">Route name</label>
      <input :id="fieldId('route-name')" type="text" v-model="model.routeName" placeholder="default-route" />
      <HelpTip>The custom domain is associated with this route once its certificate is validated, so traffic actually serves through it.</HelpTip>
    </div>
  </template>

  <template v-if="isAppGateway">
    <div class="field">
      <label :for="fieldId('certificate-source')">Certificate source</label>
      <select :id="fieldId('certificate-source')" v-model="model.certificateSource">
        <option value="keyVaultReference">Key Vault reference (gateway reads Key Vault directly)</option>
        <option value="pfx">Direct PFX upload (bot embeds the certificate; no gateway-side setup)</option>
      </select>
      <HelpTip>
        <strong>Key Vault reference</strong> requires attaching a user-assigned managed identity to the
        gateway and granting it "Key Vault Secrets User" on this certificate's Key Vault.
        <strong>Direct PFX upload</strong> skips that gateway-side setup entirely — the bot reads the
        certificate from its own Key Vault (which it already has access to) and uploads it directly, using a
        freshly generated password each time that is never stored.
      </HelpTip>
    </div>

    <div class="field">
      <label :for="fieldId('ssl-certificate-name')">SSL certificate name</label>
      <input :id="fieldId('ssl-certificate-name')" type="text" v-model="model.sslCertificateName" placeholder="my-ssl-cert" />
      <HelpTip>
        Pick any free-form name — you do <strong>not</strong> need to create this certificate on the gateway
        via the Azure Portal first. The bot creates this SSL certificate entry automatically the first time
        it distributes to this target, then keeps it up to date on every renewal according to the certificate
        source selected above.
      </HelpTip>
    </div>
  </template>

  <template v-if="isApiManagement">
    <div class="field">
      <label :for="fieldId('host-name')">Custom domain hostname</label>
      <input :id="fieldId('host-name')" type="text" v-model="model.hostName" placeholder="api.contoso.com" />
      <HelpTip>
        Must already resolve to this API Management service (CNAME to its default hostname) — the bot
        creates or updates the hostname configuration entry, but does not provision DNS records here.
      </HelpTip>
    </div>

    <div class="field">
      <label :for="fieldId('hostname-type')">Endpoint</label>
      <select :id="fieldId('hostname-type')" v-model="model.hostnameType">
        <option value="Proxy">Gateway (API traffic)</option>
        <option value="DeveloperPortal">Developer portal</option>
        <option value="Portal">Legacy portal</option>
        <option value="Management">Management</option>
        <option value="Scm">SCM</option>
        <option value="ConfigurationApi">Self-hosted gateway configuration API</option>
      </select>
    </div>

    <div class="field">
      <label :for="fieldId('certificate-source')">Certificate source</label>
      <select :id="fieldId('certificate-source')" v-model="model.certificateSource">
        <option value="keyVaultReference">Key Vault reference (recommended — service reads Key Vault directly)</option>
        <option value="pfx">Direct PFX upload (bot embeds the certificate; no service-side setup)</option>
      </select>
    </div>

    <div v-if="model.certificateSource === 'keyVaultReference'" class="field">
      <label :for="fieldId('identity-client-id')">Managed identity client ID (optional)</label>
      <input :id="fieldId('identity-client-id')" type="text" v-model="model.identityClientId" placeholder="Leave blank to use the service's system-assigned identity" />
      <HelpTip>Set this only if the service should use a specific user-assigned managed identity instead of its system-assigned one.</HelpTip>
    </div>

    <div class="field">
      <label><input type="checkbox" v-model="model.defaultSslBinding" /> Default SSL binding</label>
      <HelpTip>Serves this certificate to clients that don't send SNI. Only meaningful with multiple custom domains on the Gateway endpoint.</HelpTip>
    </div>

    <div class="field">
      <label><input type="checkbox" v-model="model.negotiateClientCertificate" /> Negotiate client certificate</label>
      <HelpTip>Requests a client certificate at TLS handshake time on this hostname. Leave off unless you rely on client-certificate authentication.</HelpTip>
    </div>
  </template>

  <template v-if="isContainerApps">
    <div class="field">
      <label :for="fieldId('environment-name')">Managed Environment name</label>
      <input :id="fieldId('environment-name')" type="text" v-model="model.environmentName" placeholder="my-environment" />
      <HelpTip>The custom domain certificate is uploaded here, not to the Container App itself.</HelpTip>
    </div>

    <div class="field">
      <label :for="fieldId('environment-resource-group')">Managed Environment resource group (optional)</label>
      <input :id="fieldId('environment-resource-group')" type="text" v-model="model.environmentResourceGroup" placeholder="Leave blank to use the Container App's own resource group" />
    </div>

    <div class="field">
      <label :for="fieldId('certificate-source')">Certificate source</label>
      <select :id="fieldId('certificate-source')" v-model="model.certificateSource">
        <option value="keyVaultReference">Key Vault reference (recommended — environment reads Key Vault directly)</option>
        <option value="pfx">Direct PFX upload (bot embeds the certificate; no environment-side setup)</option>
      </select>
    </div>

    <div v-if="model.certificateSource === 'keyVaultReference'" class="field">
      <label :for="fieldId('container-apps-identity')">Managed identity resource ID (optional)</label>
      <input :id="fieldId('container-apps-identity')" type="text" v-model="model.containerAppsIdentity" placeholder="Leave blank to use the environment's system-assigned identity" />
      <HelpTip>Set this only if the environment should use a specific user-assigned managed identity instead of its system-assigned one.</HelpTip>
    </div>
  </template>

  <template v-if="isAks">
    <div class="field">
      <label :for="fieldId('kubernetes-namespace')">Kubernetes namespace</label>
      <input :id="fieldId('kubernetes-namespace')" type="text" v-model="model.kubernetesNamespace" placeholder="web" />
    </div>

    <div class="field">
      <label :for="fieldId('secret-provider-class-name')">SecretProviderClass name</label>
      <input :id="fieldId('secret-provider-class-name')" type="text" v-model="model.secretProviderClassName" placeholder="example-com-spc" />
      <HelpTip>Created or updated automatically — you do not need to create this custom resource on the cluster yourself first.</HelpTip>
    </div>

    <div class="field">
      <label :for="fieldId('secret-name')">Kubernetes Secret name</label>
      <input :id="fieldId('secret-name')" type="text" v-model="model.secretName" placeholder="example-com-tls" />
      <HelpTip>The CSI driver syncs the certificate into a Secret of this name — point your Ingress's <code>tls.secretName</code> at it.</HelpTip>
    </div>

    <div class="field">
      <label :for="fieldId('identity-client-id')">Workload identity client ID</label>
      <input :id="fieldId('identity-client-id')" type="text" v-model="model.identityClientId" placeholder="11111111-1111-1111-1111-111111111111" />
      <HelpTip>
        The Azure Workload Identity the SecretProviderClass reads Key Vault with — must already be
        federated with a ServiceAccount in the namespace above, and granted "Key Vault Secrets
        User" on this certificate's Key Vault. Unlike other targets, there is no system-assigned
        fallback here.
      </HelpTip>
    </div>
  </template>

  <template v-if="isVirtualMachine">
    <div class="field">
      <label v-for="option in vmServiceOptions" :key="option.value">
        <input type="checkbox" :value="option.value" v-model="model.vmServices" /> {{ option.label }}
      </label>
      <HelpTip>
        The bot always keeps this machine's certificate store up to date via the Azure Key Vault
        VM extension, whether or not any service above is checked. Check the service(s) actually
        running on this machine so the bot also updates them after each renewal — leave all
        unchecked for extension-only delivery (no reload).
      </HelpTip>
    </div>
  </template>

  <template v-if="isWindowsVm && model.vmServices.includes('iis')">
    <div class="field">
      <label :for="fieldId('site-name')">IIS site name</label>
      <input :id="fieldId('site-name')" type="text" v-model="model.siteName" placeholder="Default Web Site" />
      <HelpTip>The site must already have at least one HTTPS binding.</HelpTip>
    </div>

    <div class="field">
      <label :for="fieldId('host-name')">Hostname (optional)</label>
      <select :id="fieldId('host-name')" v-model="model.hostName">
        <option value="">All bindings on this site (current behavior)</option>
        <option v-for="dnsName in certificateDnsNames" :key="dnsName" :value="dnsName">{{ dnsName }}</option>
      </select>
      <HelpTip>
        Leave on "All bindings" to rebind every HTTPS binding on the site regardless of host
        header. Pick a specific hostname to rebind only the HTTPS binding whose host header
        matches it — a binding for that host header is created automatically if the site
        doesn't already have one.
      </HelpTip>
    </div>
  </template>

  <template v-if="isWindowsVm && model.vmServices.includes('rdgateway')">
    <div class="field">
      <HelpTip>
        The Remote Desktop Gateway role service must be installed on this machine. After each
        renewal the bot selects the new certificate as the gateway's SSL certificate and restarts
        the <code>TSGateway</code> service, which briefly drops the gateway connections that are
        open at that moment.
      </HelpTip>
    </div>
  </template>

  <template v-if="isWindowsVm && model.vmServices.includes('rdsdeployment')">
    <div class="field">
      <HelpTip>
        Sets the certificate on every role of a Remote Desktop Services deployment — Gateway, Web
        Access, Publishing and Redirector — the same as running <code>Set-RDCertificate</code> for
        each. Register this on the deployment's <strong>Connection Broker</strong>. Only the roles the
        deployment has, and that are not already on the certificate, are changed. The machine fetches
        the certificate from Key Vault itself with its own managed identity (the same access the Key
        Vault extension already needs), because the extension's key can't be exported to the other
        role servers. Changing a role restarts its services, which briefly drops connections.
      </HelpTip>
    </div>
  </template>

  <template v-if="isWindowsVm && model.vmServices.includes('apache2')">
    <div class="field">
      <HelpTip>
        Apache on Windows reads PEM files rather than the Windows certificate store, so for this
        service the machine fetches the certificate from Key Vault itself using its own managed
        identity — the same identity and access the Key Vault VM extension already needs. Point
        <code>SSLCertificateFile</code> and <code>SSLCertificateKeyFile</code> at the two paths
        below once; they stay the same across every renewal.
      </HelpTip>
    </div>

    <div class="field">
      <label :for="fieldId('apache-service-name')">Apache service name (optional)</label>
      <input :id="fieldId('apache-service-name')" type="text" v-model="model.apacheServiceName" placeholder="Apache2.4" />
      <HelpTip>
        The Windows service Apache is registered under. Leave blank for <code>Apache2.4</code>,
        the name the standard Windows builds install.
      </HelpTip>
    </div>

    <div class="field">
      <label :for="fieldId('apache-cert-path')">Certificate path (optional)</label>
      <input :id="fieldId('apache-cert-path')" type="text" v-model="model.apacheCertPath" :placeholder="apacheCertPathPlaceholder" />
      <HelpTip>Full-chain PEM destination — what <code>SSLCertificateFile</code> must point at.</HelpTip>
    </div>

    <div class="field">
      <label :for="fieldId('apache-key-path')">Private key path (optional)</label>
      <input :id="fieldId('apache-key-path')" type="text" v-model="model.apacheKeyPath" :placeholder="apacheKeyPathPlaceholder" />
      <HelpTip>
        Private key PEM destination — what <code>SSLCertificateKeyFile</code> must point at. Its
        directory is locked down to SYSTEM and Administrators by the bot on every renewal.
      </HelpTip>
    </div>
  </template>
</template>
