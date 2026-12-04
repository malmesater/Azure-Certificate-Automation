import { ref } from 'vue';

import { ApiError, sendNotificationTest } from '@/api/client';
import type { NotificationTestChannel } from '@/api/types';

import type { SettingsSaveEmit } from './useSettingsSave';

/**
 * The "Send test" button on a notification target: sends one real message through the saved
 * target and reports what the other end answered, through the same saved/failed events the
 * settings panels already use for their banner.
 */
export function useNotificationTest(emit: SettingsSaveEmit, channel: NotificationTestChannel) {
  const testing = ref(false);

  async function test(id: string): Promise<void> {
    testing.value = true;

    try {
      const result = await sendNotificationTest(channel, id);

      if (result.ok) {
        emit('saved', result.message);
      } else {
        emit('failed', `Test failed: ${result.message}`);
      }
    } catch (err) {
      emit('failed', err instanceof ApiError ? err.message : 'The test could not be sent.');
    } finally {
      testing.value = false;
    }
  }

  return { testing, test };
}
