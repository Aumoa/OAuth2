import { computed, ref, watch, type Ref } from 'vue';
import { Organizations } from './Organizations.ts';

export function useApplicationManagementAccess(organizationId: Readonly<Ref<string | undefined>>) {
  const access = ref<'loading' | 'manage' | 'readOnly' | 'unavailable'>('loading');
  watch(organizationId, async (id, _previous, onCleanup) => {
    if (id === undefined) {
      access.value = 'manage';
      return;
    }

    let current = true;
    onCleanup(() => { current = false; });
    access.value = 'loading';
    try {
      const { role } = await Organizations.getAsync(id);
      if (current) {
        access.value = role === 'owner' || role === 'admin' ? 'manage' : 'readOnly';
      }
    } catch {
      if (current) {
        access.value = 'unavailable';
      }
    }
  }, { immediate: true, flush: 'sync' });

  return {
    canManage: computed(() => access.value === 'manage'),
    readOnly: computed(() => access.value === 'readOnly'),
    accessUnavailable: computed(() => access.value === 'unavailable'),
  };
}
