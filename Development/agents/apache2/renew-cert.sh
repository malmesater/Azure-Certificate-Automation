#!/bin/bash
#
# Azure Key Vault SSL Certificate Renewal Script (Apache2)
# Automatic retrieval and installation of SSL certificates from Azure Key Vault.
#
# Usage: /bin/cert/renew-cert.sh
# Logging: add to crontab or a systemd timer for automatic execution.
#
# Requirements:
#   - Azure CLI installed
#   - Azure Arc Managed Identity configured on the host
#   - The Managed Identity must have access to the Key Vault
#     (role: "Key Vault Secrets User")
#   - Apache2 installed
#

set -euo pipefail

# ============================================================================
# CONFIGURATION - UPDATE THESE VALUES
# ============================================================================

KEYVAULT="KEYVAULT-NAME"                # Your Azure Key Vault name (NOT the resource ID)
CERT_NAME="CERTIFICATE-NAME"            # Secret name in Key Vault (PFX format)
CERT_DIR="/etc/apache2/certs"           # Base directory for certificates (see CERT_PATH below)

# ============================================================================
# CONSTANTS
# ============================================================================

TMP_PFX="/tmp/cert.pfx"
LOG_PREFIX="[$(date '+%Y-%m-%d %H:%M:%S')]"

# Certificates live in a per-certificate subdirectory (Certbot-style, e.g.
# /etc/apache2/certs/example-com/fullchain.pem) rather than directly under
# CERT_DIR — this lets one machine host several certificates without their
# fullchain.pem/privkey.pem overwriting each other. Point your vhost's
# SSLCertificateFile/SSLCertificateKeyFile at this path.
CERT_PATH="$CERT_DIR/$CERT_NAME"

# ============================================================================
# FUNCTIONS
# ============================================================================

log() {
    echo "$LOG_PREFIX $1"
}

error_exit() {
    echo "$LOG_PREFIX ERROR: $1" >&2
    exit 1
}

cleanup() {
    rm -f "$TMP_PFX"
}

trap cleanup EXIT

# ============================================================================
# MAIN
# ============================================================================

log "Starting SSL certificate renewal..."

# Azure CLI is a manual, one-time prerequisite on this machine (see agents/apache2/renew-cert.sh's
# header comment / the docs) — deliberately NOT auto-installed here. Running an unattended,
# unreviewed package install as root on every renewal is a bigger risk than requiring an operator
# to install it once ahead of time, so fail fast with a clear, actionable message instead.
if ! command -v az > /dev/null 2>&1; then
    error_exit "Azure CLI ('az') is not installed. Install it manually (e.g. 'curl -sL https://aka.ms/InstallAzureCLIDeb | sudo bash' on Debian/Ubuntu, or the equivalent for your distro) and re-run — this script does not install Azure CLI automatically."
fi

# Sign in via Managed Identity
log "Authenticating to Azure via Managed Identity..."
if ! az login --identity --only-show-errors > /dev/null 2>&1; then
    error_exit "Failed to authenticate via Managed Identity. Check the Azure Arc configuration."
fi

# Fetch PFX from Key Vault
log "Retrieving certificate from Key Vault: $KEYVAULT/$CERT_NAME"
if ! az keyvault secret show \
    --vault-name "$KEYVAULT" \
    --name "$CERT_NAME" \
    --query value -o tsv 2>/dev/null | base64 -d > "$TMP_PFX"; then
    error_exit "Failed to retrieve certificate from Key Vault. Check the name and access rights."
fi

log "Extracting certificate, key, and CA chain..."

# Extract server certificate
NEW_CERT=$(openssl pkcs12 -in "$TMP_PFX" -clcerts -nokeys -passin pass: 2>/dev/null | \
    openssl x509)

if [ -z "$NEW_CERT" ]; then
    error_exit "Failed to extract the server certificate from the PFX."
fi

# Extract private key
NEW_KEY=$(openssl pkcs12 -in "$TMP_PFX" -nocerts -nodes -passin pass: 2>/dev/null | \
    openssl pkey)

if [ -z "$NEW_KEY" ]; then
    error_exit "Failed to extract the private key from the PFX."
fi

# Extract ALL CA certificates (intermediate + root)
# grep -v "^$" strips blank lines
NEW_CHAIN=$(openssl pkcs12 -in "$TMP_PFX" -cacerts -nokeys -passin pass: 2>/dev/null | \
    grep -v "^$")

if [ -z "$NEW_CHAIN" ]; then
    error_exit "Failed to extract the CA certificates from the PFX."
fi

# Combine: server cert + all CA certs
FULLCHAIN=$(printf "%s\n%s\n" "$NEW_CERT" "$NEW_CHAIN")

# Create the target directory if it does not exist
mkdir -p "$CERT_PATH"

# Compare with existing files - only write on change
if [ ! -f "$CERT_PATH/fullchain.pem" ] || \
   ! diff -q <(printf "%s\n" "$FULLCHAIN") "$CERT_PATH/fullchain.pem" > /dev/null 2>&1; then

    log "New certificate detected, installing..."

    # Write certificate and key
    printf "%s\n" "$FULLCHAIN" > "$CERT_PATH/fullchain.pem"
    printf "%s\n" "$NEW_KEY" > "$CERT_PATH/privkey.pem"

    # Set permissions
    chmod 640 "$CERT_PATH/privkey.pem"
    chown root:www-data "$CERT_PATH/privkey.pem"

    log "Certificates installed. Testing and reloading Apache2..."

    # Test Apache2 configuration
    if ! apache2ctl configtest > /dev/null 2>&1; then
        error_exit "Apache2 configuration is invalid. Certificates installed but Apache2 was not reloaded."
    fi

    # Reload Apache2
    if ! systemctl reload apache2; then
        error_exit "Failed to reload Apache2. Check the systemd status."
    fi

    log "Certificate updated and Apache2 reloaded."

else
    log "No new certificate detected - no action needed."
fi

log "Certificate renewal completed."
