/**
 * Parses/serializes the Azure DNS "Zones" pin field — mirrors the backend's
 * `AzureDnsZoneReference.Parse` exactly: "resourceGroup/zoneName" or
 * "subscriptionId/resourceGroup/zoneName" entries, comma- or newline-separated. The 2-part form
 * defaults to the provider's own Subscription ID field; the 3-part form pins an individual zone to
 * a specific subscription, so zones split across several subscriptions/resource groups can be
 * configured together.
 */
export interface DnsZoneRow {
  subscriptionId: string;
  resourceGroup: string;
  zoneName: string;
}

export function parseZoneList(raw: string): DnsZoneRow[] {
  if (!raw || !raw.trim()) {
    return [];
  }

  return raw
    .split(/[,\n\r]+/)
    .map((entry) => entry.trim())
    .filter((entry) => entry.length > 0)
    .map((entry) => entry.split('/'))
    .filter((parts) => (parts.length === 2 || parts.length === 3) && parts.every((part) => part.length > 0))
    .map((parts) =>
      parts.length === 3
        ? { subscriptionId: parts[0], resourceGroup: parts[1], zoneName: parts[2] }
        : { subscriptionId: '', resourceGroup: parts[0], zoneName: parts[1] },
    );
}

export function serializeZoneList(rows: DnsZoneRow[]): string {
  return rows
    .filter((row) => row.resourceGroup.trim() && row.zoneName.trim())
    .map((row) =>
      row.subscriptionId.trim()
        ? `${row.subscriptionId.trim()}/${row.resourceGroup.trim()}/${row.zoneName.trim()}`
        : `${row.resourceGroup.trim()}/${row.zoneName.trim()}`,
    )
    .join('\n');
}
