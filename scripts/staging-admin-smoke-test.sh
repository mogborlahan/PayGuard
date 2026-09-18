#!/usr/bin/env bash
# ═══════════════════════════════════════════════════════════════════════
# PayGuard — Admin Smoke Test (mustChangePassword-aware)
# (named "staging" for history; works against the unified "payguard" compose
# project — the former "payguard-staging" stack was merged into it, roadmap
# item 29. Default admin-api port is 5002.)
#
# Verifies the admin surface on a staging deployment WITHOUT mutating
# credentials:
#
#   1. Health + admin SPA page + deep-link wiring inside the served bundle
#   2. Unauthenticated API guards (audit-logs must 401)
#   3. Login → inspect the mustChangePassword flag
#      - flag TRUE  → the server's MustChangePasswordFilter blocks every
#        admin API call (403). This script DOES NOT rotate the password
#        to work around it (past runs did, leaving surprise audit rows and
#        a rotated credential). Instead it reports the condition, runs the
#        unauthenticated checks, and exits green with a SKIP note.
#      - flag FALSE → runs the authenticated round-trip:
#        lockdown toggle ON → audit-logs search (the exact query the UI
#        deep-link issues) → finds the row → toggle OFF (restore) →
#        self-delete guard (400 expected).
#
# Usage:
#   bash scripts/staging-admin-smoke-test.sh [admin_base_url]
#   ADMIN_API_URL=http://localhost:5004 bash scripts/staging-admin-smoke-test.sh
#
# Env:
#   ADMIN_API_URL   admin-api base (default http://localhost:5002; arg 1 wins)
#   ADMIN_EMAIL     bootstrap admin email (default admin@payguard.com)
#   ADMIN_PASSWORD  bootstrap admin password (default PayGuard_Admin_2026! —
#                   the docker-compose .env Admin__BootstrapPassword value)
#   FORCE_AUTHED=1  run authenticated checks even if mustChangePassword is set
#                   (you'll need to rotate the password yourself afterwards)
#
# Requires: curl, bash 4+
# ═══════════════════════════════════════════════════════════════════════
set -uo pipefail

ADMIN_API_URL="${1:-${ADMIN_API_URL:-http://localhost:5002}}"
ADMIN_EMAIL="${ADMIN_EMAIL:-admin@payguard.com}"
ADMIN_PASSWORD="${ADMIN_PASSWORD:-PayGuard_Admin_2026!}"
FORCE_AUTHED="${FORCE_AUTHED:-0}"

PASS=0
FAIL=0
SKIP=0
TMPDIR="$(mktemp -d)"
LOCKDOWN_TOGGLED=""
trap 'rm -rf "$TMPDIR"' EXIT

green() { echo -e "\033[32m$1\033[0m"; }
red()   { echo -e "\033[31m$1\033[0m"; }
yellow(){ echo -e "\033[33m$1\033[0m"; }
bold()  { echo -e "\033[1m$1\033[0m"; }

check()      { # check <name> <status> <expected>
  if [ "$2" = "$3" ]; then green "  ✅ $1"; PASS=$((PASS+1));
  else red "  ❌ $1 (expected $3, got $2)"; FAIL=$((FAIL+1)); fi
}
check_skip() { yellow "  ⏭️  $1"; SKIP=$((SKIP+1)); }
summary()    {
  echo ""
  bold "══════════════════════════════════════"
  bold " Result: $PASS passed, $FAIL failed, $SKIP skipped"
  [ "$FAIL" -eq 0 ] && green " SMOKE TEST PASSED" || red " SMOKE TEST FAILED"
  bold "══════════════════════════════════════"
  [ "$FAIL" -eq 0 ]
}

api() { # api <method> <path> [curl args...] → writes body to $TMPDIR/body, echoes status
  local method="$1" path="$2"; shift 2
  curl -s -o "$TMPDIR/body" -w "%{http_code}" -X "$method" "$ADMIN_API_URL$path" "$@"
}

extract() { # extract <file> <key> → first "key":"value" match
  grep -o "\"$2\":\"[^\"]*\"" "$1" 2>/dev/null | head -1 | sed "s/\"$2\":\"//;s/\"$//"
}

extract_bool() { # extract_bool <file> <key> → "true"/"false"/"" (JSON booleans are unquoted)
  grep -oE "\"$2\"[[:space:]]*:[[:space:]]*(true|false)" "$1" 2>/dev/null | head -1 | sed "s/.*://;s/[[:space:]]*//g"
}

echo ""
bold "PayGuard staging admin smoke test → $ADMIN_API_URL"
echo "══════════════════════════════════════"

# ── 1. Health ────────────────────────────────────────────────────────────
echo ""
bold "[1/5] Health"
check "/health" "$(api GET /health)" 200

# ── 2. Admin SPA + deep-link wiring ─────────────────────────────────────
echo ""
bold "[2/5] Admin SPA + audit deep-link bundle"
STATUS=$(curl -s -o "$TMPDIR/admin.html" -w "%{http_code}" "$ADMIN_API_URL/admin/")
check "GET /admin/" "$STATUS" 200

BUNDLE=$(grep -o 'index-[A-Za-z0-9_-]*\.js' "$TMPDIR/admin.html" | head -1)
if [ -n "$BUNDLE" ]; then
  green "  ✅ React bundle referenced: $BUNDLE"; PASS=$((PASS+1))
  ASSET_STATUS=$(curl -s -o "$TMPDIR/bundle.js" -w "%{http_code}" "$ADMIN_API_URL/admin/assets/$BUNDLE")
  check "GET /admin/assets/$BUNDLE" "$ASSET_STATUS" 200
  # grep -c exits 1 on zero matches — guard for set -e-less counting
  DEEPLINK_HITS=$(grep -c "View audit log" "$TMPDIR/bundle.js" || true)
  if [ "${DEEPLINK_HITS:-0}" -ge 1 ]; then
    green "  ✅ audit deep-link wiring present in bundle"
    PASS=$((PASS+1))
  else
    red "  ❌ served bundle is missing the 'View audit log' deep-link wiring (stale image?)"
    FAIL=$((FAIL+1))
  fi
else
  # ReactUi=false deployments serve the vanilla SPA instead — different markers
  if curl -s -o "$TMPDIR/vanilla.js" "$ADMIN_API_URL/admin/admin.js" && \
     grep -q "auditToastAction" "$TMPDIR/vanilla.js"; then
    green "  ✅ vanilla SPA served with audit deep-link wiring (Admin:ReactUi=false)"
    PASS=$((PASS+1))
  else
    red "  ❌ no React bundle reference and no vanilla SPA deep-link wiring found"
    FAIL=$((FAIL+1))
  fi
fi

# ── 3. Unauthenticated guards ───────────────────────────────────────────
echo ""
bold "[3/5] Unauthenticated guards"
check "audit-logs without token → 401" "$(api GET /api/v1/admin/audit-logs)" 401
check "delete user without token → 401" \
  "$(api DELETE /api/v1/admin/users/00000000-0000-0000-0000-000000000000)" 401

# ── 4. Login + mustChangePassword awareness ─────────────────────────────
echo ""
bold "[4/5] Login (mustChangePassword-aware — no rotation)"
STATUS=$(api POST /api/v1/admin/auth/login -H "Content-Type: application/json" \
  -d "{\"login\":\"$ADMIN_EMAIL\",\"password\":\"$ADMIN_PASSWORD\"}")
check "login $ADMIN_EMAIL" "$STATUS" 200

if [ "$STATUS" != "200" ]; then
  red "  Login failed — check ADMIN_EMAIL/ADMIN_PASSWORD (default matches the"
  red "  docker-compose .env Admin__BootstrapPassword value)."
  summary
  exit 1
fi

# mustChangePassword serializes as a JSON boolean (unquoted true/false) —
# string-only extraction would silently miss it and stumble into 403s below.
MCP=$(extract_bool "$TMPDIR/body" "mustChangePassword")
TOKEN=$(extract "$TMPDIR/body" "accessToken")
AUTH="Authorization: Bearer $TOKEN"

if [ "$MCP" = "true" ] && [ "$FORCE_AUTHED" != "1" ]; then
  echo ""
  yellow "  ⚠️  mustChangePassword=true — the bootstrap admin still has the"
  yellow "     one-time password. Every admin API call will be 403-blocked by"
  yellow "     MustChangePasswordFilter until someone signs into the UI and"
  yellow "     rotates it (the UI forces the change-password flow on login)."
  yellow ""
  yellow "     This script does NOT rotate credentials to work around it."
  yellow "     Rotating here would (a) put ChangePassword rows in the audit"
  yellow "     trail, (b) invalidate the password documented in .env, and"
  yellow "     (c) hide the fact that staging was never properly onboarded."
  yellow ""
  yellow "     Fix properly: sign in at $ADMIN_API_URL/admin/ and rotate,"
  yellow "     or set Admin__BootstrapPassword + reseed."
  echo ""
  SKIP=$((SKIP+2))
  check_skip "authenticated round-trip (blocked by mustChangePassword)"
  check_skip "self-delete guard (blocked by mustChangePassword)"
  summary
  exit 0
fi

if [ "$MCP" = "true" ]; then
  yellow "  FORCE_AUTHED=1 — proceeding although mustChangePassword is set;"
  yellow "  expect 403s and rotate back yourself afterwards."
fi

# ── 5. Authenticated round-trip: audit deep-link path ───────────────────
echo ""
bold "[5/5] Authenticated round-trip (lockdown toggle → audit deep-link query)"

restore_lockdown() {
  if [ -n "$LOCKDOWN_TOGGLED" ]; then
    api POST /api/v1/admin/lockdown/toggle -H "$AUTH" -H "Content-Type: application/json" \
      -d '{"aspect":"registration","enable":false,"reason":"smoke-test cleanup"}' >/dev/null
    echo ""
    green "  🧹 lockdown registration restored to disabled"
  fi
}
trap 'restore_lockdown; rm -rf "$TMPDIR"' EXIT

STATUS=$(api GET "/api/v1/admin/users?page=1&pageSize=1" -H "$AUTH")
check "users list (authed)" "$STATUS" 200

STATUS=$(api POST /api/v1/admin/lockdown/toggle -H "$AUTH" -H "Content-Type: application/json" \
  -d '{"aspect":"registration","enable":true,"reason":"smoke-test"}')
check "lockdown toggle ON" "$STATUS" 200
[ "$STATUS" = "200" ] && LOCKDOWN_TOGGLED=1

# The EXACT query the "View audit log" deep-link issues (docs §5.4):
# search=lockdown.registration must resolve the row the toggle just wrote.
STATUS=$(api GET "/api/v1/admin/audit-logs?search=lockdown.registration&pageSize=5" -H "$AUTH")
check "audit-logs deep-link search" "$STATUS" 200
if grep -q "lockdown.registration" "$TMPDIR/body"; then
  green "  ✅ audit row found by deep-link search (ToggleLockdown | lockdown.registration)"
  PASS=$((PASS+1))
else
  red "  ❌ deep-link search did not surface the audit row — UI 'View audit log' would land empty"
  FAIL=$((FAIL+1))
fi

STATUS=$(api POST /api/v1/admin/lockdown/toggle -H "$AUTH" -H "Content-Type: application/json" \
  -d '{"aspect":"registration","enable":false,"reason":"smoke-test cleanup"}')
check "lockdown toggle OFF (restore)" "$STATUS" 200
[ "$STATUS" = "200" ] && LOCKDOWN_TOGGLED=""

# Self-delete guard: last line of defense against accidental self-removal
MYID=$(echo "$TOKEN" | cut -d. -f2 | tr '_-' '/+' | awk '{l=length($0)%4; if(l)print $0"=="; else print $0}' \
  | base64 -d 2>/dev/null | grep -o '"sub":"[^"]*"' | sed 's/"sub":"//;s/"//')
if [ -n "$MYID" ]; then
  STATUS=$(api DELETE "/api/v1/admin/users/$MYID" -H "$AUTH" -H "Content-Type: application/json" -d '{"reason":"smoke"}')
  check "self-delete guard → 400" "$STATUS" 400
else
  check_skip "self-delete guard (could not decode admin id from token)"
fi

summary
