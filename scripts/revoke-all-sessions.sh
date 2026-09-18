#!/usr/bin/env bash
# ═══════════════════════════════════════════════════════════════════════
# PayGuard — Cutover Session & Token Revocation
#
# Revokes EVERY active session and token in one shot. Use at production
# cutover so that pre-deploy tokens — which carry NO must_change_password
# claim — cannot bypass the claim-based password-rotation enforcement.
# (See "Production Cutover Checklist" in docs/security/SECURITY_AUDIT.md.)
#
# What gets revoked:
#   - DB:  every Active row in identity.user_sessions  → Status='Revoked'
#   - Redis: session:* / jti:* / user_sessions:* cache keys
#   - Redis: refresh:* tokens and user_tokens:* sets
#   - Redis: blacklist:jwt:* / blacklist:user:* (clears the 7-day user
#            blacklist footgun so the NEXT login is not rejected)
#   - With --force-rotation: sets MustChangePassword=true on ALL Backend
#     (admin) users, so every admin must rotate their password at cutover.
#
# Safety rails (mirrors scripts/rotate-credentials.sh):
#   - Requires interactive confirmation unless --yes is passed.
#   - Supports --dry-run to preview SQL/commands without touching anything.
#   - Records every run in an append-only ledger (logs/credential-rotation.log).
#
# Usage:
#   bash scripts/revoke-all-sessions.sh                       # interactive
#   bash scripts/revoke-all-sessions.sh --dry-run             # preview only
#   bash scripts/revoke-all-sessions.sh --yes                 # non-interactive
#   bash scripts/revoke-all-sessions.sh --yes --force-rotation  # + force admin rotation
#
# Post-run steps (printed by the script):
#   1. All users must log in again (expected — this is the point).
#   2. With --force-rotation, every admin is forced through the change-password
#      flow on their next sign-in.
#   3. Restart not required — revocation is immediate via DB + Redis.
# ═══════════════════════════════════════════════════════════════════════
set -euo pipefail

DRY_RUN=false
ASSUME_YES=false
FORCE_ROTATION=false
ENV_FILE=".env"
LEDGER="logs/credential-rotation.log"
LOG_PREFIX="[revoke-all-sessions]"

for arg in "$@"; do
  case "$arg" in
    --dry-run) DRY_RUN=true ;;
    --yes)     ASSUME_YES=true ;;
    --force-rotation) FORCE_ROTATION=true ;;
    -h|--help)
      echo "Usage: bash scripts/revoke-all-sessions.sh [--dry-run] [--yes] [--force-rotation]"
      echo "  --dry-run         Preview the SQL and Redis commands (no changes made)"
      echo "  --yes             Skip the interactive confirmation (for CI/CD)"
      echo "  --force-rotation  Also set MustChangePassword=true on all Backend admins"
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

# ── Read DB/Redis credentials ──────────────────────────────────────────
read_env() {
  local key="$1"
  grep -E "^${key}=" "$ENV_FILE" 2>/dev/null | tail -1 | cut -d'=' -f2- || echo ""
}

PG_USER="$(read_env POSTGRES_USER)";     PG_USER="${PG_USER:-payguard}"
PG_DB="$(read_env POSTGRES_DB)";         PG_DB="${PG_DB:-payguard}"
PG_PASSWORD="$(read_env POSTGRES_PASSWORD)"; PG_PASSWORD="${PG_PASSWORD:-payguard_dev}"
REDIS_PASSWORD="$(read_env REDIS_PASSWORD)"; REDIS_PASSWORD="${REDIS_PASSWORD:-payguard_dev}"

# ── Execution helpers: prefer docker compose, fall back to host tools ───
exec_psql() {
  local sql="$1"
  if [[ "$DRY_RUN" == "true" ]]; then
    echo "$LOG_PREFIX [dry-run] psql> $sql"
    return
  fi
  if docker compose ps >/dev/null 2>&1; then
    docker compose exec -T postgres psql -U "$PG_USER" -d "$PG_DB" -v ON_ERROR_STOP=1 -c "$sql"
  else
    PGPASSWORD="$PG_PASSWORD" psql -h localhost -p "${POSTGRES_PORT:-5432}" -U "$PG_USER" -d "$PG_DB" -v ON_ERROR_STOP=1 -c "$sql"
  fi
}

exec_redis_flush() {
  local pattern="$1"
  if [[ "$DRY_RUN" == "true" ]]; then
    echo "$LOG_PREFIX [dry-run] redis> DELETE KEYS matching '$pattern'"
    return
  fi
  if docker compose ps >/dev/null 2>&1; then
    docker compose exec -T redis sh -c \
      "redis-cli -a \"$REDIS_PASSWORD\" --no-auth-warning --scan --pattern '$pattern' | xargs -r redis-cli -a \"$REDIS_PASSWORD\" --no-auth-warning DEL" \
      || true
  else
    redis-cli -a "$REDIS_PASSWORD" --no-auth-warning --scan --pattern "$pattern" \
      | xargs -r redis-cli -a "$REDIS_PASSWORD" --no-auth-warning DEL || true
  fi
}

# ── Ledger ──────────────────────────────────────────────────────────────
log_revocation() {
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

# ── Plan ────────────────────────────────────────────────────────────────
echo "$LOG_PREFIX Revocation plan:"
echo "  DB     identity.user_sessions        → all Active rows set to 'Revoked'"
echo "  Redis  session:*, jti:*, user_sessions:*  → session cache flushed"
echo "  Redis  refresh:*, user_tokens:*      → refresh tokens purged"
echo "  Redis  blacklist:jwt:*, blacklist:user:* → blacklists cleared"
if [[ "$FORCE_ROTATION" == "true" ]]; then
  echo "  DB     AspNetUsers (UserType=Backend) → MustChangePassword = true"
else
  echo "  (--force-rotation NOT set — admins are NOT forced to rotate passwords)"
fi

if [[ "$DRY_RUN" == "true" ]]; then
  echo "$LOG_PREFIX DRY RUN — no changes were made. Re-run without --dry-run to revoke."
  exit 0
fi

# ── Confirm ─────────────────────────────────────────────────────────────
if [[ "$ASSUME_YES" != "true" ]]; then
  echo ""
  echo "$LOG_PREFIX About to revoke ALL sessions and tokens ($ENV_FILE)."
  echo "$LOG_PREFIX WARNING: every signed-in user (admins AND customers) will be logged out."
  read -r -p "Type 'revoke' to continue: " CONFIRM
  if [[ "$CONFIRM" != "revoke" ]]; then
    echo "$LOG_PREFIX Aborted by user — no changes made."
    exit 1
  fi
fi

# ── Apply ───────────────────────────────────────────────────────────────
REVOKE_SQL="UPDATE identity.user_sessions
   SET \"Status\" = 'Revoked',
       \"RevokedAt\" = now(),
       \"RevokedBy\" = 'cutover-revocation',
       \"RevocationReason\" = 'CUTOVER_REVOCATION_SCRIPT'
 WHERE \"Status\" = 'Active';"

echo "$LOG_PREFIX Revoking active sessions in the database..."
exec_psql "$REVOKE_SQL"

echo "$LOG_PREFIX Flushing Redis session cache, refresh tokens and blacklists..."
exec_redis_flush "session:*"
exec_redis_flush "jti:*"
exec_redis_flush "user_sessions:*"
exec_redis_flush "refresh:*"
exec_redis_flush "user_tokens:*"
exec_redis_flush "blacklist:jwt:*"
exec_redis_flush "blacklist:user:*"

if [[ "$FORCE_ROTATION" == "true" ]]; then
  echo "$LOG_PREFIX Forcing password rotation for all Backend admins..."
  exec_psql "UPDATE identity.\"AspNetUsers\" SET \"MustChangePassword\" = true WHERE \"UserType\" = 1;"
fi

# ── Ledger entry ────────────────────────────────────────────────────────
log_revocation "REVOKED ALL SESSIONS AND TOKENS
  env=$ENV_FILE force_rotation=$FORCE_ROTATION db=${PG_USER}@${PG_DB}"

echo "$LOG_PREFIX DONE — all sessions and tokens revoked."
echo ""
echo "$LOG_PREFIX NEXT STEPS:"
echo "  1. All users (admins and customers) must sign in again — expected."
echo "  2. With --force-rotation, every admin is forced through the change-password"
echo "     flow on their next sign-in (MustChangePasswordFilter enforces 403)."
echo "  3. Recorded in $LEDGER."
echo ""
echo "$LOG_PREFIX NOTE: this clears blacklist:user:* (the 7-day user-blacklist footgun),"
echo "so the next logins are NOT rejected — unlike using the admin 'Revoke Tokens' action alone."
