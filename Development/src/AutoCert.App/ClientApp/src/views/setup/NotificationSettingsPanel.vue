<script setup lang="ts">
import { ref, watch } from 'vue';

import type { EmailRecipientGroupSummary, SettingsCatalog, SettingsSnapshot } from '@/api/types';
import EmailRecipientGroupsPanel from '@/views/setup/EmailRecipientGroupsPanel.vue';
import NotificationChannelsPanel from '@/views/setup/NotificationChannelsPanel.vue';
import ServiceDeskTargetsPanel from '@/views/setup/ServiceDeskTargetsPanel.vue';
import WebhookTargetsPanel from '@/views/setup/WebhookTargetsPanel.vue';

const props = defineProps<{ current: SettingsSnapshot; catalog: SettingsCatalog | null }>();
const emit = defineEmits<{ saved: [message: string]; failed: [message: string] }>();

// The e-mail channel refuses to enable a provider with no recipient groups, and the groups are
// managed one panel further down — so the count is tracked here, between the two.
const recipientGroupCount = ref(0);

watch(
  () => props.current.email.recipientGroups,
  (groups) => (recipientGroupCount.value = groups?.length ?? 0),
  { immediate: true },
);

function onGroupsChanged(groups: EmailRecipientGroupSummary[]) {
  recipientGroupCount.value = groups.length;
}
</script>

<template>
  <WebhookTargetsPanel
    :targets="current.notifications.targets"
    @saved="emit('saved', $event)"
    @failed="emit('failed', $event)"
  />

  <ServiceDeskTargetsPanel
    :targets="current.serviceDesk.targets ?? []"
    :catalog="catalog"
    @saved="emit('saved', $event)"
    @failed="emit('failed', $event)"
  />

  <NotificationChannelsPanel
    :email="current.email"
    :recipient-group-count="recipientGroupCount"
    @saved="emit('saved', $event)"
    @failed="emit('failed', $event)"
  />

  <EmailRecipientGroupsPanel
    :groups="current.email.recipientGroups ?? []"
    @changed="onGroupsChanged"
    @saved="emit('saved', $event)"
    @failed="emit('failed', $event)"
  />
</template>
