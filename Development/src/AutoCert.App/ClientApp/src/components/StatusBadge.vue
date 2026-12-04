<script setup lang="ts">
import { computed } from 'vue';

import type { CertificateItem } from '@/api/types';
import { getCertificateStatus } from '@/utils/certificates';

import StatusPill from '@/components/StatusPill.vue';

const props = defineProps<{
  certificate: CertificateItem;
}>();

const status = computed(() => getCertificateStatus(props.certificate));
</script>

<template>
  <StatusPill :tier="status.kind" :label="status.label" />
</template>
