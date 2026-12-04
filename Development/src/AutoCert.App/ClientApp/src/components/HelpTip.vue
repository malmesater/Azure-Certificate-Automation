<script lang="ts">
let nextId = 0;
</script>

<script setup lang="ts">
import { nextTick, onBeforeUnmount, ref } from 'vue';

/**
 * A "?" button that reveals a field's explanatory help text on demand, so forms show their
 * controls rather than paragraphs of prose. Drop-in for `<p class="help">`: put it anywhere
 * inside a `.field` and it pins itself to the field's top-right corner (see forms.css).
 *
 * Hover or keyboard focus previews the text; a click pins it open until the next click,
 * Escape, a click elsewhere, or a scroll. The popover is teleported to <body> with fixed
 * positioning, because dialogs scroll internally and would otherwise clip it.
 *
 * Keep short, state-dependent messages (errors, "nothing available", inline action links) as
 * visible `<p class="help">` — only static explanation belongs in here.
 */
const id = `help-tip-${++nextId}`;

const open = ref(false);
const pinned = ref(false);
const button = ref<HTMLButtonElement | null>(null);
const popover = ref<HTMLDivElement | null>(null);
const position = ref({ top: 0, left: 0 });

const GAP = 6;
const MARGIN = 8;
let closeTimer: number | undefined;

async function show(): Promise<void> {
  window.clearTimeout(closeTimer);
  if (open.value) return;
  open.value = true;
  await nextTick();
  place();
  document.addEventListener('pointerdown', onOutsidePointer, true);
  document.addEventListener('keydown', onKeydown, true);
  window.addEventListener('scroll', hide, true);
  window.addEventListener('resize', hide);
}

function hide(): void {
  window.clearTimeout(closeTimer);
  open.value = false;
  pinned.value = false;
  document.removeEventListener('pointerdown', onOutsidePointer, true);
  document.removeEventListener('keydown', onKeydown, true);
  window.removeEventListener('scroll', hide, true);
  window.removeEventListener('resize', hide);
}

/** Right-aligned under the button; flipped above it when there's no room below; clamped to the viewport. */
function place(): void {
  if (!button.value || !popover.value) return;
  const anchor = button.value.getBoundingClientRect();
  const { offsetWidth: width, offsetHeight: height } = popover.value;

  const left = Math.min(Math.max(anchor.right - width, MARGIN), window.innerWidth - width - MARGIN);
  const below = anchor.bottom + GAP;
  const top = below + height > window.innerHeight - MARGIN && anchor.top - GAP - height >= MARGIN
    ? anchor.top - GAP - height
    : below;

  position.value = { top, left };
}

function onClick(): void {
  if (pinned.value) {
    hide();
    return;
  }
  pinned.value = true;
  void show();
}

function onPointerEnter(event: PointerEvent): void {
  // Touch has no hover; a tap arrives as a click and pins instead.
  if (event.pointerType === 'mouse') void show();
}

function onPointerLeave(event: PointerEvent): void {
  if (event.pointerType !== 'mouse' || pinned.value) return;
  // A short grace period lets the pointer travel from the button into the popover (to select or copy text).
  closeTimer = window.setTimeout(hide, 150);
}

function onOutsidePointer(event: PointerEvent): void {
  const target = event.target as Node;
  if (button.value?.contains(target) || popover.value?.contains(target)) return;
  hide();
}

function onKeydown(event: KeyboardEvent): void {
  if (event.key !== 'Escape') return;
  // Close the tip only, not the dialog it sits in.
  event.stopPropagation();
  hide();
  button.value?.focus();
}

function onBlur(event: FocusEvent): void {
  if (pinned.value) return;
  const next = event.relatedTarget as Node | null;
  if (next && popover.value?.contains(next)) return;
  hide();
}

onBeforeUnmount(hide);
</script>

<template>
  <button
    ref="button"
    type="button"
    class="help-tip"
    :class="{ 'is-open': open }"
    aria-label="More information"
    :aria-expanded="open"
    :aria-controls="id"
    @click="onClick"
    @focus="show"
    @blur="onBlur"
    @pointerenter="onPointerEnter"
    @pointerleave="onPointerLeave"
  >?</button>
  <Teleport to="body">
    <div
      v-if="open"
      :id="id"
      ref="popover"
      class="help-tip__popover"
      role="tooltip"
      :style="{ top: `${position.top}px`, left: `${position.left}px` }"
      @pointerenter="onPointerEnter"
      @pointerleave="onPointerLeave"
    >
      <slot />
    </div>
  </Teleport>
</template>
