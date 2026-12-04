import type { WebhookEventName } from '@/api/types';

/** Shared across the webhook target dialog, e-mail recipient group dialog, and service desk form. */
export const WEBHOOK_EVENT_OPTIONS: { value: WebhookEventName; label: string }[] = [
  { value: 'Completed', label: 'Certificate issued/renewed/distributed' },
  { value: 'Failed', label: 'Certificate issuance/renewal/distribution failed' },
  { value: 'UpdateAvailable', label: 'A newer AutoCert version is available' },
  { value: 'CredentialRotated', label: 'Entra ID credential rotated' },
  { value: 'CredentialRotationFailed', label: 'Entra ID credential rotation failed' },
];
