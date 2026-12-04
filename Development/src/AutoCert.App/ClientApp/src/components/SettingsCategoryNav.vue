<script setup lang="ts">
import type { Component } from 'vue';

export interface SettingsCategory {
  id: string;
  label: string;
  description: string;
  icon: Component;
}

defineProps<{
  categories: SettingsCategory[];
  active: string;
}>();

const emit = defineEmits<{ select: [id: string] }>();
</script>

<template>
  <nav class="settings-nav" aria-label="Settings categories">
    <button
      v-for="category in categories"
      :key="category.id"
      type="button"
      class="settings-nav__item"
      :class="{ 'is-active': active === category.id }"
      :aria-current="active === category.id ? 'true' : undefined"
      @click="emit('select', category.id)"
    >
      <component :is="category.icon" :size="17" aria-hidden="true" />
      <span>
        <strong>{{ category.label }}</strong>
        <small>{{ category.description }}</small>
      </span>
    </button>
  </nav>
</template>
