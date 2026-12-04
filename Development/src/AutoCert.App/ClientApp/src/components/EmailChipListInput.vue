<script setup lang="ts">
import { ref, useTemplateRef } from 'vue';
import { X } from 'lucide-vue-next';

/**
 * A tag/chip input for entering several e-mail addresses (or any short strings) as a list instead
 * of a raw comma-separated text field — used for the "Automation owner e-mail(s)" field and for
 * e-mail recipient groups' addresses. Press Enter/comma/Tab or paste a comma/newline-separated
 * blob to add entries; Backspace on an empty draft removes the last chip.
 */
const props = defineProps<{
  modelValue: string[];
  placeholder?: string;
}>();

const emit = defineEmits<{ 'update:modelValue': [string[]] }>();

const draft = ref('');
const inputRef = useTemplateRef<HTMLInputElement>('input');

function commitDraft() {
  const value = draft.value.trim().replace(/,+$/, '').trim();
  draft.value = '';

  if (!value || props.modelValue.includes(value)) {
    return;
  }

  emit('update:modelValue', [...props.modelValue, value]);
}

function onKeydown(event: KeyboardEvent) {
  if (event.key === 'Enter' || event.key === ',' || event.key === 'Tab') {
    if (draft.value.trim()) {
      event.preventDefault();
      commitDraft();
    }
    return;
  }

  if (event.key === 'Backspace' && !draft.value && props.modelValue.length > 0) {
    removeAt(props.modelValue.length - 1);
  }
}

function onPaste(event: ClipboardEvent) {
  const text = event.clipboardData?.getData('text') ?? '';

  if (!/[,\n]/.test(text)) {
    return;
  }

  event.preventDefault();

  const parts = text
    .split(/[,\n\r]+/)
    .map((part) => part.trim())
    .filter((part) => part.length > 0);

  const merged = [...props.modelValue];

  for (const part of parts) {
    if (!merged.includes(part)) {
      merged.push(part);
    }
  }

  emit('update:modelValue', merged);
}

function removeAt(index: number) {
  const next = props.modelValue.slice();
  next.splice(index, 1);
  emit('update:modelValue', next);
}
</script>

<template>
  <div class="chip-input" @click="inputRef?.focus()">
    <span v-for="(value, index) in modelValue" :key="value" class="chip-input__chip">
      {{ value }}
      <button type="button" class="chip-input__remove" title="Remove" @click.stop="removeAt(index)">
        <X :size="12" aria-hidden="true" />
      </button>
    </span>
    <input
      ref="input"
      type="text"
      v-model="draft"
      class="chip-input__field"
      :placeholder="modelValue.length === 0 ? placeholder : ''"
      @keydown="onKeydown"
      @blur="commitDraft"
      @paste="onPaste"
    />
  </div>
</template>
