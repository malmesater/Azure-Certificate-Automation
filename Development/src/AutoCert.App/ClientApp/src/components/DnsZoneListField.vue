<script setup lang="ts">
import { ref, watch } from 'vue';
import { Plus, Trash2 } from 'lucide-vue-next';

import { parseZoneList, serializeZoneList, type DnsZoneRow } from '@/utils/dnsZones';

const props = defineProps<{ modelValue: string }>();
const emit = defineEmits<{ 'update:modelValue': [string] }>();

const rows = ref<DnsZoneRow[]>(parseZoneList(props.modelValue));

// Re-hydrate if the parent resets the underlying field value out from under us (e.g. switching
// which DNS provider is selected, or opening the dialog for a different provider).
watch(
  () => props.modelValue,
  (value) => {
    if (value !== serializeZoneList(rows.value)) {
      rows.value = parseZoneList(value);
    }
  },
);

watch(
  rows,
  () => emit('update:modelValue', serializeZoneList(rows.value)),
  { deep: true },
);

function addRow() {
  rows.value.push({ subscriptionId: '', resourceGroup: '', zoneName: '' });
}

function removeRow(index: number) {
  rows.value.splice(index, 1);
}
</script>

<template>
  <div class="dns-zone-list">
    <p v-if="rows.length === 0" class="help" style="margin-top: 0">
      No zones pinned yet — every zone visible in the subscription above will be listed.
    </p>

    <div v-for="(row, index) in rows" :key="index" class="dns-zone-row">
      <input type="text" v-model="row.subscriptionId" placeholder="Subscription (optional — uses the one above)" />
      <input type="text" v-model="row.resourceGroup" placeholder="Resource group" />
      <input type="text" v-model="row.zoneName" placeholder="Zone / domain name (e.g. example.com)" />
      <button class="icon-only-button" type="button" title="Remove zone" @click="removeRow(index)">
        <Trash2 :size="15" aria-hidden="true" />
      </button>
    </div>

    <button class="icon-button" type="button" @click="addRow">
      <Plus :size="15" aria-hidden="true" />
      <span>Add zone</span>
    </button>
  </div>
</template>
