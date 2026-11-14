#!/usr/bin/env bash
# ═══════════════════════════════════════════════════════════════════════
# PayGuard — Post-Deploy Credential Rotation
#
# Rotates internally-managed signing secrets after each production
# deployment (§2 item 7 of PAYGUARD_ENVIRONMENT_SEPARATION_ARCHITECTURE).
#
# What gets rotated (secrets the application manages itself):
#   - JWT__SECRET            (≥32 chars) — invalidates all issued tokens,
#                            forcing every session to re-authenticate.
#   - AuditExport__SigningKey — re-keys the verifiable audit export HMAC.
#   - PaymentLink__SigningKey — re-keys payment-link HMAC signatures.
#
# External provider credentials (Paystack, Prembly, Twilio, etc.) are
# deliberately NOT rotated here — they are rotated in the provider dashboards.
#
# Safety rails:
#   - Backs up .env to .env.backup-<timestamp> before any modification.
#   - Requires interactive confirmation unless --yes is passed.
#   - Supports --dry-run to preview changes without touching anything.
#   - Records every rotation in an append-only ledger (logs/credential-rotation.log).
#
# Usage:
#   bash scripts/rotate-credentials.sh                # interactive
#   bash scripts/rotate-credentials.sh --dry-run      # preview only
#   bash scripts/rotate-credentials.sh --yes          # non-interactive (CI/CD)
#
# Post-rotation steps (printed by the script):
#   1. Restart both APIs so the new secrets are loaded.
#   2. All users must log in again (expected — this is the point).
#   3. Re-issue any external payment links signed with the old key.
# ═══════════════════════════════════════════════════════════════════════
set -euo pipefail

DRY_RUN=false
ASSUME_YES=false
ENV_FILE=".env"
LEDGER="logs/credential-rotation.log"
LOG_PREFIX="[rotate-credentials]"

for arg in "$@"; do
  case "$arg" in
    --dry-run) DRY_RUN=true ;;
    --yes)     ASSUME_YES=true ;;
    -h|--help)
      echo "Usage: bash scripts/rotate-credentials.sh [--dry-run] [--yes]"
      echo "  --dry-run   Preview which secrets would rotate (no changes made)"
      echo "  --yes       Skip the interactive confirmation (for CI/CD)"
      exit 0
      ;;
    *) echo "$LOG_PREFIX Unknown argument: $arg" >&2; exit 1 ;;
  esac
done

# ── Locate .env ─────────────────────────────────────────────────────────
if [[ ! -f "$ENV_FILE" ]]; then
  if [[ -f "../.env" ]]; then ENV_FILE="../.env"; else
    echo "$LOG_PREFIX ERROR: .env not found. Copy .env.example to .env first." >&2
    exit 1
  fi
fi

# ── Secret generation (openssl preferred, /dev/urandom fallback) ──────
gen_secret() {
  local bytes="$1"
  if command -v openssl >/dev/null 2>&1; then
    openssl rand -base64 "$bytes" | tr -d '\n/+=' | cut -c1-"$bytes"
  else
    # Fallback: hex from /dev/urandom (always ≥ 32 chars for JWT)
    head -c 64 /dev/urandom | od -An -tx1 | tr -d ' \n' | cut -c1-"$bytes"
  fi
}

# ── Rotation ledger (append-only) ───────────────────────────────────────
log_rotation() {
  if [[ "$DRY_RUN" == "true" ]]; then return; fi
  mkdir -p "$(dirname "$LEDGER")"
  chmod 700 "$(dirname "$LEDGER")" 2>/dev/null || true
  local who="${SUDO_USER:-${USER:-unknown}}"
  {
    echo "--- $(date -u +%Y-%m-%dT%H:%M:%SZ) actor=$who host=$(hostname 2>/dev/null || echo unknown)"
    printf '%s\n' "$1"
  } >> "$LEDGER"
  chmod 600 "$LEDGER" 2>/dev/null || true
}

# ── Load current values ─────────────────────────────────────────────────
read_env() {
  local key="$1"
  grep -E "^${key}=" "$ENV_FILE" 2>/dev/null | tail -1 | cut -d'=' -f2- || echo ""
}

set_env() {
  local key="$1" value="$2"
  if grep -qE "^${key}=" "$ENV_FILE"; then
    # In-place update (escape ampersands for sed replacement)
    local escaped
    escaped=$(printf '%s' "$value" | sed 's/[&/\\]/\\&/g')
    sed -i "s|^${key}=.*|${key}=${escaped}|" "$ENV_FILE"
  else
    printf '\n%s=%s\n' "$key" "$value" >> "$ENV_FILE"
  fi
}

# ── Plan ────────────────────────────────────────────────────────────────
NEW_JWT=$(gen_secret 48)
NEW_AUDIT=$(gen_secret 48)
NEW_PAYLINK=$(gen_secret 48)

OLD_JWT=$(read_env "JWT__SECRET")
OLD_AUDIT=$(read_env "AuditExport__SigningKey")
OLD_PAYLINK=$(read_env "PaymentLink__SigningKey")

has_jwt=$([[ -n "$OLD_JWT" && "$OLD_JWT" != "your_jwt_secret_key_at_least_32_characters_long" ]] && echo yes || echo no)
has_audit=$([[ -n "$OLD_AUDIT" ]] && echo yes || echo no)
has_paylink=$([[ -n "$OLD_PAYLINK" ]] && echo yes || echo no)

status_of() { [[ "$1" == "yes" ]] && echo "<set>" || echo "<missing>"; }

echo "$LOG_PREFIX Credential rotation plan:"
echo "  JWT__SECRET             $(status_of "$has_jwt") → <new ${#NEW_JWT} chars>"
echo "  AuditExport__SigningKey $(status_of "$has_audit") → <new ${#NEW_AUDIT} chars>"
echo "  PaymentLink__SigningKey $(status_of "$has_paylink") → <new ${#NEW_PAYLINK} chars>"

# ── Confirm ─────────────────────────────────────────────────────────────
if [[ "$DRY_RUN" == "true" ]]; then
  echo "$LOG_PREFIX DRY RUN — no files were changed. Re-run without --dry-run to rotate."
  exit 0
fi

if [[ "$ASSUME_YES" != "true" ]]; then
  echo ""
  echo "$LOG_PREFIX About to rotate signing secrets in $ENV_FILE."
  echo "$LOG_PREFIX WARNING: rotating JWT__SECRET invalidates ALL active sessions."
  read -r -p "Type 'rotate' to continue: " CONFIRM
  if [[ "$CONFIRM" != "rotate" ]]; then
    echo "$LOG_PREFIX Aborted by user — no changes made."
    exit 1
  fi
fi

# ── Backup ──────────────────────────────────────────────────────────────
BACKUP="${ENV_FILE}.backup-$(date +%Y%m%d-%H%M%S)"
cp -p "$ENV_FILE" "$BACKUP"
chmod 600 "$BACKUP"
echo "$LOG_PREFIX Backup written: $BACKUP"

# ── Apply rotation ──────────────────────────────────────────────────────
set_env "JWT__SECRET" "$NEW_JWT"
set_env "AuditExport__SigningKey" "$NEW_AUDIT"
set_env "PaymentLink__SigningKey" "$NEW_PAYLINK"

# ── Ledger entry ────────────────────────────────────────────────────────
log_rotation "ROTATED JWT__SECRET, AuditExport__SigningKey, PaymentLink__SigningKey
  backup=$BACKUP jwt_before=$has_jwt audit_before=$has_audit paylink_before=$has_paylink"

echo "$LOG_PREFIX DONE — signing secrets rotated in $ENV_FILE."
echo ""
echo "$LOG_PREFIX NEXT STEPS:"
echo "  1. Restart both APIs (Web on :5001, Admin on :5002) so the new secrets load."
echo "  2. All users will need to log in again (sessions invalidated by design)."
echo "  3. Any externally-shared payment links must be re-issued (old HMAC key retired)."
echo "  4. Rotation recorded in $LEDGER. Old values are in $BACKUP (destroy after verification)."
