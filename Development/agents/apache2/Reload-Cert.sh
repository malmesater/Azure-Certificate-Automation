#!/bin/bash
#
# Azure Key Vault SSL Certificate - Apache2 Reload Script
# Reloads Apache2 once the Azure Key Vault VM extension has synced a renewed certificate into its
# on-disk store.
#
# This script does NOT talk to Key Vault or fetch any certificate itself. The Azure Key Vault VM
# extension (Microsoft.Azure.KeyVault/KeyVaultForLinux) is what keeps
# <certificateStoreLocation>/<vault>.<cert>.pem (a stable symlink to the latest version) in sync
# with Key Vault - this script only waits for the expected certificate to show up there, then
# reloads Apache2 so it actually picks up the new file (the extension has no reload hook of its
# own; Apache2 caches the loaded certificate in memory until reloaded, even though the file path
# never changes). The bot only runs this after every distribution attempt for a target with this
# web server type - see agents/apache2/renew-cert.sh's own header for the older, standalone
# fetch-and-install script this replaces on the push path (kept only as an optional manual
# pull-fallback now).
#
# Usage: bash Reload-Cert.sh
#
# Requirements:
#   - The Azure Key Vault VM extension (KeyVaultForLinux) already installed and observing this
#     certificate (the distributor ensures this before ever running this script), with an `acls`
#     entry granting the Apache2 service user read access to the private key - see
#     docs/setup/azure-arc-machines/installation.md's `serviceUser` parameter.
#   - Apache2 installed.
#

set -euo pipefail

# ============================================================================
# CONFIGURATION - UPDATE THESE VALUES
# ============================================================================

KEYVAULT_NAME="KEYVAULT-NAME"                # Key Vault name the extension is configured against
CERT_NAME="CERTIFICATE-NAME"                 # Secret name in Key Vault
EXPECTED_THUMBPRINT="EXPECTED-THUMBPRINT"    # SHA1 thumbprint (uppercase hex, no separators) the extension is expected to have synced

# ============================================================================
# CONSTANTS
# ============================================================================

# Matches the extension's own default (KeyVaultExtensionSettings.DefaultLinuxCertificateStoreLocation)
# - the distributor never overrides certificateStoreLocation, so this is always where the stable
# symlink actually lands.
CERT_STORE="/var/lib/waagent/Microsoft.Azure.KeyVault.Store"
CERT_PATH="$CERT_STORE/$KEYVAULT_NAME.$CERT_NAME.pem"

LOG_DIR="/var/log/autocert"
LOG_PATH="$LOG_DIR/reload-cert-$CERT_NAME-apache2.log"

# Tracks the thumbprint this script last successfully reloaded Apache2 for, so a run that finds
# nothing changed doesn't reload (and briefly interrupt) Apache2 for no reason. Deliberately not
# derived from Apache2's own runtime state (there's no cheap, reliable way to ask a running Apache2
# "what certificate are you currently serving") - this is the same idempotency shape
# agents/apache2/renew-cert.sh used (diffing the file it was about to write), just against the
# thumbprint instead of the full file content.
STATE_DIR="/opt/autocert/state"
STATE_PATH="$STATE_DIR/$CERT_NAME-apache2.last-thumbprint"

# How long to wait for the Key Vault VM extension to sync the certificate into the stable symlink
# before giving up. Matches agents/windows-iis/Bind-Cert.ps1's budget - the extension's own sync
# isn't instant even when force-triggered by the distributor updating its ARM resource.
MAX_WAIT_SECONDS=300
POLL_INTERVAL_SECONDS=10

# ============================================================================
# FUNCTIONS
# ============================================================================

log() {
    mkdir -p "$LOG_DIR" 2>/dev/null || true
    local entry
    entry="[$(date '+%Y-%m-%d %H:%M:%S')] $1"
    echo "$entry"
    echo "$entry" >> "$LOG_PATH" 2>/dev/null || true
}

error_exit() {
    log "ERROR: $1"
    exit 1
}

# Deliberately validated by SHAPE (40 hex chars) rather than by comparing against the literal
# "EXPECTED-THUMBPRINT" placeholder text - RunCommandScripts.RenderLinuxScript's substitution is a
# global find/replace, so a literal-text comparison against that same placeholder string, sitting
# right here in this file, would ALSO get rewritten by the very substitution it's trying to detect
# the absence of. A shape check has no such self-reference problem - see
# agents/windows-iis/Bind-Cert.ps1's identical guard for the full rationale.
if [[ ! "$EXPECTED_THUMBPRINT" =~ ^[A-Fa-f0-9]{40}$ ]]; then
    error_exit "No valid expected thumbprint was substituted into this script (got '$EXPECTED_THUMBPRINT') - it must be rendered by the distributor, not run as-is."
fi

# Reads the leaf certificate's SHA1 fingerprint from a PEM file, stripped to bare uppercase hex
# (no "SHA1 Fingerprint=" prefix, no colons) - the same format DistributionContext.Thumbprint uses.
# `openssl x509` reads only the first PEM block in a multi-certificate chain file by default, which
# is exactly the leaf certificate here (the extension writes leaf, then intermediates, then root).
# Echoes nothing (rather than failing) when the file doesn't exist yet - the wait loop below treats
# an empty result as "not synced yet", not an error.
read_fingerprint() {
    local path="$1"
    if [ ! -f "$path" ]; then
        return 0
    fi
    openssl x509 -in "$path" -noout -fingerprint -sha1 2>/dev/null | cut -d'=' -f2 | tr -d ':'
}

emit_result() {
    local status="$1" reason="$2"
    echo "##ACR-RESULT## status=$status thumbprint=$EXPECTED_THUMBPRINT site=apache2 bindings=1 reason=$reason"
}

# ============================================================================
# MAIN
# ============================================================================

log "Starting Apache2 certificate reload for '$CERT_NAME' (expecting thumbprint $EXPECTED_THUMBPRINT)..."

waited=0
fingerprint="$(read_fingerprint "$CERT_PATH")"
while [ "$fingerprint" != "$EXPECTED_THUMBPRINT" ] && [ "$waited" -lt "$MAX_WAIT_SECONDS" ]; do
    log "Certificate not yet synced to $CERT_PATH (found '${fingerprint:-<absent>}') - waiting for the Key Vault extension ($waited/$MAX_WAIT_SECONDS sec)..."
    sleep "$POLL_INTERVAL_SECONDS"
    waited=$((waited + POLL_INTERVAL_SECONDS))
    fingerprint="$(read_fingerprint "$CERT_PATH")"
done

if [ "$fingerprint" != "$EXPECTED_THUMBPRINT" ]; then
    log "Error: certificate did not appear at $CERT_PATH with the expected thumbprint within $MAX_WAIT_SECONDS seconds."
    emit_result "FAILED" "cert-not-synced-timeout"
    exit 1
fi

log "Certificate confirmed at $CERT_PATH after $waited sec."

mkdir -p "$STATE_DIR"
last_reloaded="$(cat "$STATE_PATH" 2>/dev/null || true)"

if [ "$last_reloaded" = "$EXPECTED_THUMBPRINT" ]; then
    log "No new certificate detected - no action needed."
    emit_result "SKIPPED" "no-change-needed"
    exit 0
fi

log "Testing Apache2 configuration..."
if ! apache2ctl configtest > /dev/null 2>&1; then
    log "Error: Apache2 configuration is invalid. Certificate is synced but Apache2 was not reloaded."
    emit_result "FAILED" "apache2-config-invalid"
    exit 1
fi

log "Reloading Apache2..."
if ! systemctl reload apache2; then
    log "Error: failed to reload Apache2. Check the systemd status."
    emit_result "FAILED" "reload-failed"
    exit 1
fi

if ! systemctl is-active --quiet apache2; then
    log "Error: Apache2 is not active after reload."
    emit_result "FAILED" "service-inactive-after-reload"
    exit 1
fi

echo "$EXPECTED_THUMBPRINT" > "$STATE_PATH"

log "Certificate updated and Apache2 reloaded."
emit_result "SUCCEEDED" "new-cert-reloaded"
log "Certificate reload completed."
exit 0
