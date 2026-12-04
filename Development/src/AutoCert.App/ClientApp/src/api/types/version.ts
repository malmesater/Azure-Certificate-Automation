// Mirrors AutoCert.App.Models.VersionInfo — keep in sync with the C# type.

/** The running version and, when the release source could be reached, the newest published one. */
export interface VersionInfo {
  current: string;
  /** Null when the newest version could not be determined (no release source, or it was unreachable). */
  latest: string | null;
  updateAvailable: boolean;
  /** The newest release's page (its GitHub Release); null for a release storage source. */
  releaseUrl: string | null;
}
