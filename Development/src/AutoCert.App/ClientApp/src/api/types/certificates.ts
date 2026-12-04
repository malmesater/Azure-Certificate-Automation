// Mirrors AutoCert.App.Models — keep in sync with the C# types.
// Certificates, their policies and renewals, and the DNS zones they are issued for.

export interface CertificateItem {
  /** Name of the Key Vault this certificate lives in — the bot's home vault, or one of the additionally configured managed vaults. */
  vaultName: string;
  id: string;
  name: string;
  dnsNames: string[];
  dnsProviderName: string;
  createdOn: string;
  expiresOn: string;
  x509Thumbprint?: string | null;
  keyType?: string | null;
  keySize?: number | null;
  keyCurveName?: string | null;
  reuseKey?: boolean | null;
  enabled: boolean;
  /** Whether automatic ACME renewal runs for this certificate — distinct from `enabled` (the Key Vault certificate's own enabled state). */
  rotationEnabled: boolean;
  isIssuedByAutoCert: boolean;
  isSameEndpoint: boolean;
  acmeEndpoint?: string | null;
  dnsAlias?: string | null;
  profile?: string | null;
  /** Which configured ACME account issued/renews this certificate. Null means the default account. */
  acmeAccountId?: string | null;
  tags?: Record<string, string> | null;
}

export interface CertificatePolicyItem {
  /** Which vault to issue into (new certificates) or which vault this was read from (renewals). Omit to use the home vault. */
  vaultName?: string | null;
  certificateName: string;
  dnsNames: string[];
  dnsProviderName: string;
  keyType: 'RSA' | 'EC';
  keySize?: number | null;
  keyCurveName?: string | null;
  reuseKey?: boolean | null;
  dnsAlias?: string | null;
  profile?: string | null;
  /** Which configured ACME account should issue this certificate. Omit to use the default account
   * (see Settings → ACME Client → Accounts) — only relevant when more than one account is configured. */
  acmeAccountId?: string | null;
  tags?: Record<string, string> | null;
}

/** Editable settings on an already-issued certificate — DNS provider, automatic-rotation on/off,
 * and which ACME account renews it. No re-issuance happens; the next scheduled renewal picks up
 * the new metadata. */
export interface CertificateSettingsUpdateItem {
  dnsProviderName: string;
  rotationEnabled: boolean;
  /** Which configured ACME account should renew this certificate going forward. Null/omitted means the default account. */
  acmeAccountId?: string | null;
}

export interface DnsZoneItem {
  name: string;
}

export interface DnsZoneGroup {
  dnsProviderName: string;
  dnsZones: DnsZoneItem[];
}

export interface CertificateRenewalItem {
  vaultName: string;
  certificateName: string;
  status: string;
  statusKind: string;
  message: string;
  nextCheck?: string | null;
  lastCheckedAt?: string | null;
}

