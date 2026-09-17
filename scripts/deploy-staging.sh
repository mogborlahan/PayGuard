#!/usr/bin/env bash
# ═══════════════════════════════════════════════════════════════════════
# PayGuard — Staging Deploy Wrapper
#
# The dev stack (docker-compose.yml, project "payguard") and the staging
# stack (docker-compose.staging.yml, project "payguard-staging") share one
# Docker host. Staging must therefore pin its HOST port mappings away from
# the dev defaults or `docker compose up` fails with
# "port is already allocated" (seen 2026-09-17: staging redis tried 6379
# while dev redis held it, recreating half the stack).
#
# This wrapper exports the pinned defaults below unless already set in the
# environment, then passes everything through to compose. The root .env is
# still auto-loaded by compose for the remaining variables (passwords etc.).
#
# Pinned host-port map (dev default → staging):
#   PAYGUARD_PORT    5000 → 5003   (web/api)
#   ADMIN_API_PORT   5002 → 5004   (admin api — :5003 is the web app!)
#   POSTGRES_PORT    5432 → 5433
#   REDIS_PORT       6379 → 6380
#   MAILPIT_UI_PORT  8025 → 8026   (compose default already 8026)
#
# Usage (any compose command/args):
#   bash scripts/deploy-staging.sh up -d
#   bash scripts/deploy-staging.sh up -d --build payguard-api payguard-admin-api
#   bash scripts/deploy-staging.sh ps
#   bash scripts/deploy-staging.sh logs -f payguard-api
#
# Override an individual pin if needed:
#   ADMIN_API_PORT=5104 bash scripts/deploy-staging.sh up -d
# ═══════════════════════════════════════════════════════════════════════
set -euo pipefail

cd "$(dirname "$0")/.."

: "${PAYGUARD_PORT:=5003}";    export PAYGUARD_PORT
: "${ADMIN_API_PORT:=5004}";   export ADMIN_API_PORT
: "${POSTGRES_PORT:=5433}";    export POSTGRES_PORT
: "${REDIS_PORT:=6380}";       export REDIS_PORT
: "${MAILPIT_UI_PORT:=8026}";  export MAILPIT_UI_PORT

exec docker compose -p payguard-staging -f docker-compose.staging.yml "$@"
