// Mirrors AutoCert.App.Models — keep in sync with the C# types.
// Outbound notification channels: webhooks, service desk tickets and e-mail.

import type { ProviderFieldValue } from './settings';

export type WebhookPayloadType = 'Auto' | 'Generic' | 'Teams' | 'Slack';

export type WebhookEventName =
  | 'Completed'
  | 'Failed'
  | 'AutomationFailed'
  | 'CredentialRotated'
  | 'CredentialRotationFailed'
  | 'UpdateAvailable';

export interface WebhookTargetSummary {
  id: string;
  label?: string | null;
  events: WebhookEventName[];
  payloadType: WebhookPayloadType;
}

export interface NotificationSettings {
  targets: WebhookTargetSummary[];
}

/** Add or edit one webhook target. Blank `endpoint` with a non-null `id` means "keep the existing endpoint" — the URL is never echoed back by GetSettings. */
export interface WebhookTargetUpsertRequest {
  id?: string | null;
  endpoint?: string | null;
  label?: string | null;
  events: WebhookEventName[];
  payloadType: WebhookPayloadType;
}

export type ServiceDeskProviderName = 'None' | 'ServiceNow' | 'Zammad';

/**
 * One configured service desk destination. Several can be configured at once, each with its own
 * provider and event subset. A deployment still on the legacy single-provider settings reports
 * them as one synthesized target, so the UI only ever deals with this list.
 */
export interface ServiceDeskTargetSummary {
  id: string;
  providerKey: string;
  displayName: string;
  baseUrl: string;
  label?: string | null;
  events: WebhookEventName[];
  fields: ProviderFieldValue[];
}

/** Add or edit one service desk target. Blank secret fields — and a blank `baseUrl` on an edit — mean "keep the existing value". */
export interface ServiceDeskTargetUpsertRequest {
  id?: string | null;
  providerKey?: string | null;
  baseUrl?: string | null;
  label?: string | null;
  events: WebhookEventName[];
  fields?: Record<string, string>;
}

/** The pre-Phase-44 single-service-desk block. Superseded by `serviceDeskTargetUpsert`/`serviceDeskTargetRemove`. */
export interface ServiceDeskSettings {
  provider: ServiceDeskProviderName;
  baseUrl?: string | null;
  username?: string | null;
  password?: string | null;
  passwordConfigured: boolean;
  apiToken?: string | null;
  apiTokenConfigured: boolean;
  group?: string | null;
  requesterEmail?: string | null;
  events: WebhookEventName[];
  /** Read-only: populated by GetSettings, ignored by UpdateSettings. */
  targets?: ServiceDeskTargetSummary[];
}

export type EmailProviderName = 'None' | 'Graph' | 'Smtp';

export interface EmailRecipientGroupSummary {
  id: string;
  label?: string | null;
  recipients: string[];
  events: WebhookEventName[];
}

export interface EmailSettings {
  provider: EmailProviderName;
  graphSenderUserPrincipalName?: string | null;
  smtpHost?: string | null;
  smtpPort: number;
  smtpUseSsl: boolean;
  smtpUsername?: string | null;
  smtpPassword?: string | null;
  smtpPasswordConfigured: boolean;
  smtpFromAddress?: string | null;
  /** Read-only: populated by GetSettings, ignored by UpdateSettings (recipient groups are managed via `emailRecipientGroupUpsert`/`emailRecipientGroupRemove`). */
  recipientGroups?: EmailRecipientGroupSummary[];
}

export interface EmailRecipientGroupUpsertRequest {
  id?: string | null;
  label?: string | null;
  recipients: string[];
  events: WebhookEventName[];
}

export type NotificationTestChannel = 'webhook' | 'serviceDesk' | 'email';

/** A failed test is a normal answer (ok: false), not an HTTP error. */
export interface NotificationTestResult {
  ok: boolean;
  message: string;
}
