<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { useI18n } from 'vue-i18n';
import { listOfflineAccessAsync, revokeOfflineAccessAsync, type OfflineAccessApplication } from '../api/offlineAccess';

const { t } = useI18n();
const applications = ref<OfflineAccessApplication[]>([]);
const loading = ref(true);
const revoking = ref(false);
const error = ref<string | null>(null);

onMounted(async () => {
  try {
    applications.value = await listOfflineAccessAsync();
  } catch {
    error.value = t('app.offlineAccess.loadFailed');
  } finally {
    loading.value = false;
  }
});

async function revokeAsync(application: OfflineAccessApplication): Promise<void> {
  if (revoking.value || !window.confirm(t('app.offlineAccess.confirm', { client: application.clientName }))) {
    return;
  }

  revoking.value = true;
  error.value = null;
  try {
    await revokeOfflineAccessAsync(application.clientId);
    applications.value = applications.value.filter(item => item.clientId !== application.clientId);
  } catch {
    error.value = t('app.offlineAccess.revokeFailed');
  } finally {
    revoking.value = false;
  }
}
</script>

<template>
  <section class="offline-access-panel" aria-labelledby="offline-access-title">
    <h2 id="offline-access-title">{{ t('app.offlineAccess.title') }}</h2>
    <p v-if="error" role="alert">{{ error }}</p>
    <p v-else-if="loading" role="status">{{ t('app.offlineAccess.loading') }}</p>
    <p v-else-if="applications.length === 0">{{ t('app.offlineAccess.empty') }}</p>
    <ul v-if="applications.length > 0">
      <li v-for="application in applications" :key="application.clientId">
        <span>{{ application.clientName }}</span>
        <button type="button" class="app-button" :disabled="revoking" @click="revokeAsync(application)">
          {{ t('app.offlineAccess.revoke') }}
        </button>
      </li>
    </ul>
  </section>
</template>

<style scoped>
.offline-access-panel {
  display: grid;
  gap: 12px;
  padding: 20px;
  border: 1px solid var(--border);
  border-radius: 16px;
}

h2, p, ul {
  margin: 0;
}

h2 {
  font-size: 1rem;
}

ul {
  padding: 0;
  list-style: none;
}

li {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding-block: 8px;
  overflow-wrap: anywhere;
}

button {
  flex: none;
}
</style>
