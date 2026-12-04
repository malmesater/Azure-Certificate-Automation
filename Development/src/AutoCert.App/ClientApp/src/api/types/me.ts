// Mirrors AutoCert.App.Models.CallerCapabilities — keep in sync with the C# type.

/** What the signed-in caller may see and do — drives which nav sections the SPA shows, using the
 * exact same checks the API itself enforces (Services/AppRoleService.cs), so there is one
 * rulebook rather than two. */
export interface CallerCapabilities {
  canReadCertificates: boolean;
  canIssueCertificate: boolean;
  canRevokeCertificate: boolean;
  canReadDistributionTargets: boolean;
  canManageDistributionTargets: boolean;
  canReadEntraDirectory: boolean;
  canManageEntraCredentials: boolean;
  canReadSettings: boolean;
  isAdmin: boolean;
  /** Scope names the caller may tag automations/credential targets with — the only ones the API accepts. Empty when no scope groups apply to them. */
  assignableScopes: string[];
}
