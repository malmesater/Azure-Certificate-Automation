export function createCertificateName(dnsName: string): string {
  return dnsName.trim().replaceAll('*', 'wildcard').replaceAll('.', '-');
}
