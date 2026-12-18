/**
 * Directory endpoints offered as presets in the setup UI, so an operator does not have to paste a
 * URL for a CA the bot already knows about. Anything not listed here is still usable via the
 * "Custom endpoint…" option.
 *
 * DigiCert's preset URL was confirmed against DigiCert's own developer API
 * docs (dev.digicert.com/certcentral-apis/services-api/api-keys/acme-external-account-binding.html),
 * whose EAB-creation response example returns this exact `acme_directory_url` — not yet exercised
 * end-to-end (account creation, order, DNS-01, issuance) against a live DigiCert account.
 *
 * Telia CA-Service's production URL was confirmed against Telia's own directory endpoint
 * (support.trust.telia.com/acmehelp_sv.html), which returns a live ACME v2 directory with
 * `externalAccountRequired: true`. The staging (pre-production) URL comes from Telia PKI support,
 * which grants staging access on request. Both have been used end-to-end for issuance.
 */
export const ACME_ENDPOINT_PRESETS = [
  { value: 'https://acme-v02.api.letsencrypt.org/directory', label: "Let's Encrypt — production" },
  { value: 'https://acme-staging-v02.api.letsencrypt.org/directory', label: "Let's Encrypt — staging (for testing, untrusted certs)" },
  { value: 'https://emea.acme.atlas.globalsign.com/directory', label: 'GlobalSign Atlas' },
  { value: 'https://dv.acme-v02.api.pki.goog/directory', label: 'Google Trust Services' },
  { value: 'https://acme.ssl.com/sslcom-dv-ecc', label: 'SSL.com (ECC)' },
  { value: 'https://acme.ssl.com/sslcom-dv-rsa', label: 'SSL.com (RSA)' },
  { value: 'https://acme.zerossl.com/v2/DV90', label: 'ZeroSSL' },
  { value: 'https://acme.digicert.com/v2/acme/directory', label: 'DigiCert' },
  { value: 'https://acme.trust.telia.com/directory', label: 'Telia CA-Service' },
  { value: 'https://pp-acme.trust.telia.com/directory', label: 'Telia CA-Service — staging (pre-production, for testing)' },
  // Sorted by label rather than hand-ordered above, so the dropdown stays alphabetical however
  // entries get added — a new CA can be appended wherever it reads best next to its own
  // documentation note, without anyone having to remember to slot it into the right position.
].sort((left, right) => left.label.localeCompare(right.label));

/**
 * Endpoint the setup UI pre-selects for a deployment that hasn't configured one yet. Named
 * explicitly rather than taken as ACME_ENDPOINT_PRESETS[0], which stopped meaning "Let's Encrypt"
 * the moment the list above became alphabetical — the first entry is now DigiCert, an EAB-requiring
 * commercial CA that nobody should land on by accident.
 */
export const DEFAULT_ACME_ENDPOINT = 'https://acme-v02.api.letsencrypt.org/directory';

/** RSA key sizes the ACME account defaults may be set to. */
export const RSA_KEY_SIZE_OPTIONS = [2048, 3072, 4096];

/** Elliptic curves the ACME account defaults may be set to. */
export const EC_CURVE_OPTIONS = ['P-256', 'P-384', 'P-521', 'P-256K'];
