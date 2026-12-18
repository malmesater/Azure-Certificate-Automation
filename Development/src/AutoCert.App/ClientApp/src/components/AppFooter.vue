<script setup lang="ts">
/** Extracted from App.vue's inline <footer> so the attribution (left) and the running version
 * (right) can share one flex row instead of one centered line. */
defineProps<{
  version: string;
  /** Set only when a newer release than `version` is published. */
  latestVersion?: string | null;
  /** The newer release's page, when the release source has one (GitHub Releases). */
  releaseUrl?: string | null;
}>();

const repositoryUrl = 'https://github.com/malmesater/Azure-Certificate-Automation';
// The update instructions: the "Update from GitHub" portal button, Update.ps1, and why re-running
// an installation button is not the way to update.
const updateGuideUrl = `${repositoryUrl}/blob/main/Deployment/docs/getting-started/deployment-setup.md#updating-from-the-azure-portal`;
</script>

<template>
  <footer v-if="version" class="app-footer">
    <div class="app-footer__inner">
      <span class="app-footer__brand">
        Created by
        <a :href="repositoryUrl" target="_blank" rel="noopener noreferrer">malmesater</a>
      </span>
      <span class="app-footer__version">
        Version {{ version }}
        <template v-if="latestVersion">
          ·
          <a v-if="releaseUrl" :href="releaseUrl" target="_blank" rel="noopener noreferrer" class="app-footer__update">
            Version {{ latestVersion }} is available
          </a>
          <span v-else class="app-footer__update">Version {{ latestVersion }} is available</span>
          ·
          <a :href="updateGuideUrl" target="_blank" rel="noopener noreferrer" class="app-footer__update">
            How to update
          </a>
        </template>
      </span>
    </div>
  </footer>
</template>
