<script setup lang="ts">
import { Pencil, Plus, Send, Trash2 } from 'lucide-vue-next';

/** One row: whatever identifies it, plus the two lines of text shown on the card. */
export interface SettingsCardItem {
  key: string;
  name: string;
  subtext: string;
}

defineProps<{
  title: string;
  addLabel: string;
  emptyText: string;
  items: SettingsCardItem[];
  busy?: boolean;
  /** Shows a "Send test" button on every row. */
  testable?: boolean;
}>();

const emit = defineEmits<{ add: []; edit: [key: string]; remove: [key: string]; test: [key: string] }>();
</script>

<template>
  <div class="panel">
    <div class="table-toolbar">
      <div>
        <h2 class="section-heading">{{ title }}</h2>
        <div class="section-meta">{{ items.length }} configured</div>
      </div>
      <div class="table-toolbar__actions">
        <button class="icon-button" type="button" :disabled="busy" @click="emit('add')">
          <Plus :size="16" aria-hidden="true" />
          <span>{{ addLabel }}</span>
        </button>
      </div>
    </div>

    <p class="help" style="margin-top: 0"><slot name="help" /></p>

    <div v-if="items.length === 0" class="empty-state">{{ emptyText }}</div>

    <div v-else class="dns-provider-list">
      <div v-for="item in items" :key="item.key" class="dns-provider-card">
        <div>
          <div class="dns-provider-card__name">{{ item.name }}</div>
          <div class="cell-subtext">{{ item.subtext }}</div>
        </div>
        <div class="row-actions">
          <button v-if="testable" class="icon-button" type="button" :disabled="busy" @click="emit('test', item.key)">
            <Send :size="15" aria-hidden="true" />
            <span>Send test</span>
          </button>
          <button class="icon-button" type="button" :disabled="busy" @click="emit('edit', item.key)">
            <Pencil :size="15" aria-hidden="true" />
            <span>Edit</span>
          </button>
          <button class="icon-button" type="button" :disabled="busy" @click="emit('remove', item.key)">
            <Trash2 :size="15" aria-hidden="true" />
            <span>Remove</span>
          </button>
        </div>
      </div>
    </div>
  </div>
</template>
