#!/usr/bin/env bash
# ═══════════════════════════════════════════════════════════════════════
# PayGuard — Staging DB Auto-Refresh
#
# Refreshes the staging database from a production snapshot that has been
# run through the anonymization pipeline (scripts/anonymize-for-staging.sql).
# Production data NEVER flows into staging in identifiable form.
#
# Flow:
#   1. pg_dump production → snapshot.sql  (schema + data, no ownership)
#   2. Restore snapshot into staging
#   3. Apply scripts/anonymize-for-staging.sql (masks PII, resets balances,
#      clears tokens, resets mock/test state)
#   4. Optional: vacuum + analyze for query-plan sanity
#
# Usage:
#   PROD_DB_URL="postgres://user:pass@prod-host:5432/payguard" \
#   STAGING_DB_URL="postgres://user:pass@staging-host:5432/payguard_staging" \
#   bash scripts/refresh-staging.sh
#
# To schedule (nightly), add a crontab entry:
#   0 3 * * *  PROD_DB_URL=... STAGING_DB_URL=... /path/to/scripts/refresh-staging.sh >> /var/log/payguard-staging-refresh.log 2>&1
# ═══════════════════════════════════════════════════════════════════════
set -euo pipefail

# ── Load .env (if present) ──────────────────────────────────────────────
if [[ -f .env ]]; then
  set -a
  # shellcheck disable=SC1091
  source .env
  set +a
fi

PROD_DB_URL="${PROD_DB_URL:-}"
STAGING_DB_URL="${STAGING_DB_URL:-}"
ANON_SQL="${ANON_SQL:-scripts/anonymize-for-staging.sql}"
SNAPSHOT_DIR="${SNAPSHOT_DIR:-/tmp}"
TIMESTAMP="$(date +%Y%m%d-%H%M%S)"
SNAPSHOT="${SNAPSHOT_DIR}/payguard-snapshot-${TIMESTAMP}.sql"
LOG_PREFIX="[refresh-staging]"

if [[ -z "$PROD_DB_URL" || -z "$STAGING_DB_URL" ]]; then
  echo "$LOG_PREFIX ERROR: PROD_DB_URL and STAGING_DB_URL are required." >&2
  echo "$LOG_PREFIX Usage: PROD_DB_URL=... STAGING_DB_URL=... bash scripts/refresh-staging.sh" >&2
  exit 1
fi

if [[ ! -f "$ANON_SQL" ]]; then
  echo "$LOG_PREFIX ERROR: anonymization script not found at $ANON_SQL" >&2
  exit 1
fi

# ── Safety rails ─────────────────────────────────────────────────────────
# Refuse to run when STAGING_DB_URL points at something that looks like prod.
if [[ "$STAGING_DB_URL" == *"prod"* ]]; then
  echo "$LOG_PREFIX ERROR: STAGING_DB_URL appears to point at production ('prod' in URL). Aborting." >&2
  exit 1
fi

if [[ -z "${FORCE_REFRESH:-}" ]]; then
  echo "$LOG_PREFIX About to OVERWRITE the staging database with an anonymized production snapshot."
  echo "$LOG_PREFIX Staging target: $STAGING_DB_URL"
  read -r -p "Type 'yes' to continue: " CONFIRM
  if [[ "$CONFIRM" != "yes" ]]; then
    echo "$LOG_PREFIX Aborted by user."
    exit 1
  fi
fi

# ── Step 1: Dump production ──────────────────────────────────────────────
echo "$LOG_PREFIX Step 1/4: Dumping production schema + data (no ownership/privileges)..."
pg_dump \
  --dbname="$PROD_DB_URL" \
  --file="$SNAPSHOT" \
  --no-owner \
  --no-privileges \
  --format=plain \
  --clean \
  --if-exists

SNAPSHOT_SIZE=$(du -h "$SNAPSHOT" | cut -f1)
echo "$LOG_PREFIX Snapshot written: $SNAPSHOT ($SNAPSHOT_SIZE)"

# ── Step 2: Restore into staging ─────────────────────────────────────────
echo "$LOG_PREFIX Step 2/4: Restoring snapshot into staging..."
psql --dbname="$STAGING_DB_URL" --file="$SNAPSHOT" --set=ON_ERROR_STOP=1

# ── Step 3: Anonymize ────────────────────────────────────────────────────
echo "$LOG_PREFIX Step 3/4: Applying anonymization pipeline ($ANON_SQL)..."
psql --dbname="$STAGING_DB_URL" --file="$ANON_SQL" --set=ON_ERROR_STOP=1

# ── Step 4: Post-refresh maintenance ─────────────────────────────────────
echo "$LOG_PREFIX Step 4/4: Running VACUUM ANALYZE on staging..."
psql --dbname="$STAGING_DB_URL" --command="VACUUM ANALYZE;"

# ── Cleanup ──────────────────────────────────────────────────────────────
rm -f "$SNAPSHOT"
echo "$LOG_PREFIX DONE: staging refreshed from anonymized production snapshot."
echo "$LOG_PREFIX Next: restart staging APIs to clear in-memory caches."
