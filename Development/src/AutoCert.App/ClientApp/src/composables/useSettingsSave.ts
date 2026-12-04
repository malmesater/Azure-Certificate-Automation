import { ref } from 'vue';

import { ApiError, updateSettings } from '@/api/client';
import type { UpdateSettingsRequest } from '@/api/types';

/** What every settings panel reports back to <SetupView>. */
export type SettingsSaveEmit = {
  (event: 'saved', message: string): void;
  (event: 'failed', message: string): void;
};

/**
 * The save/report cycle every settings panel repeats: flip a busy flag, PATCH the settings, and
 * tell the parent whether it worked. Nothing takes effect until the service restarts, which is why
 * a successful save only ever reports back — <SetupView> owns the "restart owed" banner.
 */
export function useSettingsSave(emit: SettingsSaveEmit) {
  const saving = ref(false);

  /**
   * @param onSuccess Applies the change to local state before the parent is told. Runs only on a
   * successful save, and mirrors what a restart+reload would return — the server has not restarted
   * to pick the change up yet, so re-fetching would still show the old value.
   */
  async function save(
    request: UpdateSettingsRequest,
    successMessage: string,
    failureMessage = 'Save failed.',
    onSuccess?: () => void,
  ): Promise<boolean> {
    saving.value = true;

    try {
      await updateSettings(request);
      onSuccess?.();
      emit('saved', successMessage);
      return true;
    } catch (err) {
      emit('failed', err instanceof ApiError ? err.message : failureMessage);
      return false;
    } finally {
      saving.value = false;
    }
  }

  return { saving, save };
}

/**
 * A client-side id for a brand-new entry, so it stays editable before the restart+reload that would otherwise hand one back.
 * Hyphen-free: some entries (service desk targets) put the id into an app setting name, and Azure
 * rejects hyphens there ("AppSetting with name ... is not allowed"). Matches the server's own `Guid.ToString("n")`.
 */
export function newEntryId(existingId: string | null): string {
  return existingId ?? crypto.randomUUID().replaceAll('-', '');
}

/** Replaces the entry with the same id, or appends it. */
export function upsertById<T extends { id: string }>(items: T[], entry: T): T[] {
  const index = items.findIndex((item) => item.id === entry.id);

  if (index >= 0) {
    const next = [...items];
    next[index] = entry;
    return next;
  }

  return [...items, entry];
}
