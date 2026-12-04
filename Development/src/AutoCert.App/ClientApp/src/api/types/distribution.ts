// Mirrors AutoCert.App.Models — keep in sync with the C# types.
// Distribution targets — where a renewed certificate gets pushed.

export interface DistributionTargetItem {
  id: string;
  /** Vault the certificate lives in. Blank means the home vault (registrations created before multi-vault support existed). */
  vaultName: string;
  certificateName: string;
  targetType: string;
  subscriptionId: string;
  resourceGroup: string;
  resourceName: string;
  parameters: Record<string, string>;
  tags: Record<string, string>;
  /** E-mail addresses of the people/team responsible for this automation. */
  owners: string[];
  /** Restricts which callers can see/manage this target (Phase 40 Part 2) — must match one of the
   * Settings page's configured scope groups to have any effect. Null/absent means unscoped. */
  scope?: string | null;
  enabled: boolean;
  createdAtUtc: string;
  updatedAtUtc: string;
  lastOutcome?: 'Succeeded' | 'Skipped' | 'Failed' | 'Running' | 'InProgress' | null;
  lastRunUtc?: string | null;
  lastError?: string | null;
}

export interface DistributionTargetPolicyItem {
  /** Vault the target certificate lives in. Omit to default to the home vault. */
  vaultName?: string;
  certificateName: string;
  targetType: string;
  subscriptionId?: string;
  resourceGroup?: string;
  resourceName?: string;
  parameters?: Record<string, string>;
  tags?: Record<string, string>;
  owners?: string[];
  scope?: string | null;
  enabled: boolean;
}

export interface DistributionTargetUpdateItem {
  subscriptionId?: string;
  resourceGroup?: string;
  resourceName?: string;
  parameters?: Record<string, string>;
  tags?: Record<string, string>;
  owners?: string[];
  scope?: string | null;
  enabled: boolean;
}


/** One Azure resource the bot's identity can see — a pick-list entry when registering an automation (`GET /api/azure-resources`). */
export interface AzureResourceItem {
  id: string;
  name: string;
  resourceGroup: string;
  subscriptionId: string;
  subscriptionName?: string | null;
  location?: string | null;
}
