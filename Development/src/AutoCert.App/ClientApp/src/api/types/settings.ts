// Mirrors AutoCert.App.Models — keep in sync with the C# types.
// The setup page's settings surface: DNS providers, ACME accounts, and the settings snapshot.

import type {
  EmailRecipientGroupUpsertRequest,
  EmailSettings,
  NotificationSettings,
  ServiceDeskSettings,
  ServiceDeskTargetUpsertRequest,
  WebhookTargetUpsertRequest,
} from './notifications';

/** Field metadata shared by every pluggable provider catalog — see `ProviderFieldDescriptor`. */
export interface ProviderFieldDescriptor {
  name: string;
  label: string;
  isSecret: boolean;
  required: boolean;
  defaultValue?: string | null;
  helpText?: string | null;
  /** Rendered as a text area rather than a single-line input — a JSON body template, say. */
  isMultiline?: boolean;
}

export interface DnsProviderFieldDescriptor extends ProviderFieldDescriptor {
  isZoneList?: boolean;
}

export interface DnsProviderDescriptor {
  key: string;
  displayName: string;
  fields: DnsProviderFieldDescriptor[];
}

export type ServiceDeskAuthMode =
  | 'Basic'
  | 'StaticToken'
  | 'ApiKeyAsBasicUser'
  | 'EmailTokenAsBasic'
  | 'Bearer'
  | 'OAuth2ClientCredentials';

export interface ServiceDeskProviderDescriptor {
  key: string;
  displayName: string;
  authMode: ServiceDeskAuthMode;
  fields: ProviderFieldDescriptor[];
  /** Names of fields of which at least one must be set, for providers accepting more than one credential shape. */
  anyOfRequiredFields: string[];
  baseUrlPlaceholder?: string | null;
  docsUrl?: string | null;
}

export interface SettingsCatalog {
  dnsProviders: DnsProviderDescriptor[];
  serviceDesks: ServiceDeskProviderDescriptor[];
}

/** The configured value of one provider field. A secret's `value` is never echoed back — `hasValue` is the only signal one is set. */
export interface ProviderFieldValue {
  name: string;
  value?: string | null;
  hasValue: boolean;
  isSecret: boolean;
}

export type DnsProviderFieldValue = ProviderFieldValue;

export interface AcmeAccountSummary {
  id: string;
  name?: string | null;
  eabKeyId?: string | null;
  eabHmacKeyConfigured: boolean;
  eabAlgorithm?: string | null;
  isDefault: boolean;
}

/** Add or edit one ACME account. Blank `eabHmacKey` with a non-null `id` means "keep the existing HMAC key" — it is never echoed back by GetSettings. */
export interface AcmeAccountUpsertRequest {
  id?: string | null;
  name?: string | null;
  eabKeyId?: string | null;
  eabHmacKey?: string | null;
  eabAlgorithm: string;
  isDefault: boolean;
}

export interface AcmeSettings {
  endpoint: string;
  contacts: string;
  /** Every ACME account (EAB credential set) currently configured. Most CAs only ever need one;
   * some require a separate account per certificate product. Add/edit/remove one
   * at a time via `acmeAccountUpsert`/`acmeAccountRemove` on `UpdateSettingsRequest`. */
  accounts: AcmeAccountSummary[];
  defaultKeyType: 'RSA' | 'EC';
  defaultKeySize: number;
  defaultKeyCurveName: string;
}

export interface ConfiguredDnsProvider {
  key: string;
  displayName: string;
  fields: DnsProviderFieldValue[];
}

export interface BrandingSettings {
  /** A data: URI (customer-uploaded via the Settings > Branding panel), rendered in the web UI's
   * top nav. Null means no custom logo has been configured — the default UI is unchanged. */
  customLogoDataUri: string | null;
}

/** One configured Entra security-group-to-scope mapping (Phase 40 Part 2). Not a secret, always echoed back in full. */
export interface ScopeGroupSummary {
  id: string;
  scopeName: string;
  entraGroupObjectId: string;
  displayName?: string | null;
}

/** Add or edit one scope group mapping. Blank `id` means a new entry. */
export interface ScopeGroupUpsertRequest {
  id?: string | null;
  scopeName: string;
  entraGroupObjectId: string;
  displayName?: string | null;
}

export interface SettingsSnapshot {
  acme: AcmeSettings;
  notifications: NotificationSettings;
  serviceDesk: ServiceDeskSettings;
  email: EmailSettings;
  configuredDnsProviders: ConfiguredDnsProvider[];
  version: string;
  branding: BrandingSettings;
  /** Every configured Entra security-group-to-scope mapping (Phase 40 Part 2). */
  scopeGroups: ScopeGroupSummary[];
}

export interface GetSettingsResponse {
  catalog: SettingsCatalog;
  current: SettingsSnapshot;
}

export interface UpdateSettingsRequest {
  acme?: AcmeSettings;
  /** Add or edit one ACME account. Mutually exclusive with `acmeAccountRemove`. */
  acmeAccountUpsert?: AcmeAccountUpsertRequest;
  /** Id of a configured ACME account to remove. Mutually exclusive with `acmeAccountUpsert`. */
  acmeAccountRemove?: string;
  serviceDesk?: ServiceDeskSettings;
  /** Saves the shared e-mail channel (provider/SMTP/Graph fields) only — recipient groups go through `emailRecipientGroupUpsert`/`emailRecipientGroupRemove`. */
  email?: EmailSettings;
  branding?: BrandingSettings;
  /** Add or edit one webhook target. Mutually exclusive with `webhookTargetRemove`. */
  webhookTargetUpsert?: WebhookTargetUpsertRequest;
  /** Id of a configured webhook target to remove. Mutually exclusive with `webhookTargetUpsert`. */
  webhookTargetRemove?: string;
  /** Add or edit one service desk target. Mutually exclusive with `serviceDeskTargetRemove`. */
  serviceDeskTargetUpsert?: ServiceDeskTargetUpsertRequest;
  /** Id of a configured service desk target to remove. Mutually exclusive with `serviceDeskTargetUpsert`. */
  serviceDeskTargetRemove?: string;
  /** Add or edit one e-mail recipient group. Mutually exclusive with `emailRecipientGroupRemove`. */
  emailRecipientGroupUpsert?: EmailRecipientGroupUpsertRequest;
  /** Id of a configured e-mail recipient group to remove. Mutually exclusive with `emailRecipientGroupUpsert`. */
  emailRecipientGroupRemove?: string;
  /** Key of the DNS provider being added or edited (upsert). Mutually exclusive with `dnsProviderRemove`. */
  dnsProviderType?: string;
  dnsProviderFields?: Record<string, string>;
  /** Key of a configured DNS provider to remove. Mutually exclusive with `dnsProviderType`. */
  dnsProviderRemove?: string;
  /** Add or edit one scope group mapping (Phase 40 Part 2). Mutually exclusive with `scopeGroupRemove`. */
  scopeGroupUpsert?: ScopeGroupUpsertRequest;
  /** Id of a configured scope group mapping to remove. Mutually exclusive with `scopeGroupUpsert`. */
  scopeGroupRemove?: string;
  /** Restart the Function App now so this (and any other previously-saved but not-yet-applied)
   * change actually takes effect. Omit/false to save without restarting — app settings changes
   * don't take effect until a restart regardless, so several can be saved in a row and applied
   * with one restart at the end. Can be sent alone (no other fields) to just restart. */
  restartService?: boolean;
}

