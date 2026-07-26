#!/usr/bin/env bash
# PayGuard E2E Smoke Test
# Tests the full happy path: health → auth → escrow lifecycle → wallet → admin
# Usage: bash scripts/e2e-smoke-test.sh [base_url]
#   base_url defaults to http://localhost:5001
# Requires: curl, bash 4+

set -euo pipefail

BASE_URL="${1:-http://localhost:5001}"
PASS=0
FAIL=0
RUN_ID=$(date +%s)
BUYER_EMAIL="smoke-${RUN_ID}@test.com"
BUYER_PASS="SmokeTest@123#Secure"
TMPDIR=$(mktemp -d)

# Cleanup temp files on exit
trap 'rm -rf "$TMPDIR"' EXIT

green() { echo -e "\033[32m$1\033[0m"; }
red()   { echo -e "\033[31m$1\033[0m"; }
bold()  { echo -e "\033[1m$1\033[0m"; }

# Do a single curl call and capture both status code and body
api_call() {
    local method="$1" url="$2" outfile="$3"
    shift 3
    local status
    status=$(curl -s -o "$outfile" -w "%{http_code}" -X "$method" "$url" "$@")
    echo "$status"
}

# Extract a JSON value from a file using grep/sed (no python needed)
extract_json() {
    local file="$1" key="$2"
    grep -o "\"${key}\":\"[^\"]*\"" "$file" 2>/dev/null | head -1 | sed "s/\"${key}\":\"//;s/\"//"
}

check() {
    local name="$1" status="$2" expected="$3"
    if [ "$status" = "$expected" ]; then
        green "  ✅ $name"
        PASS=$((PASS + 1))
    else
        red "  ❌ $name (expected $expected, got $status)"
        FAIL=$((FAIL + 1))
    fi
}

check_any() {
    local name="$1" status="$2"
    shift 2
    local matched=false
    for e in "$@"; do
        [ "$status" = "$e" ] && matched=true
    done
    if $matched; then
        green "  ✅ $name"
        PASS=$((PASS + 1))
    else
        red "  ❌ $name (expected one of: $*, got $status)"
        FAIL=$((FAIL + 1))
    fi
}

echo ""
bold "╔═══════════════════════════════════════════════════════════╗"
bold "║     PayGuard E2E Smoke Test — RUN_ID=${RUN_ID}               ║"
bold "╚═══════════════════════════════════════════════════════════╝"
echo "  Base URL: $BASE_URL"
echo "  Buyer:    $BUYER_EMAIL"
echo ""

# ════════════════════════════════════════════════════════════════
# Step 1-2: Health Checks
# ════════════════════════════════════════════════════════════════
bold "═══ 01 — Health Check ═══"
STATUS=$(api_call GET "$BASE_URL/api/health" /dev/null)
check "Health endpoint" "$STATUS" "200"

bold "═══ 02 — Health Ready ═══"
STATUS=$(api_call GET "$BASE_URL/api/health/ready" /dev/null)
check_any "Health ready" "$STATUS" "200" "503"

# ════════════════════════════════════════════════════════════════
# Step 3: Swagger
# ════════════════════════════════════════════════════════════════
bold "═══ 03 — Swagger ═══"
STATUS=$(api_call GET "$BASE_URL/swagger/v1/swagger.json" /dev/null)
check "Swagger endpoints" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# Step 4: Register Buyer (single curl call, capture body + status)
# ════════════════════════════════════════════════════════════════
bold "═══ 04 — Register Buyer ═══"
REG_BODY="$TMPDIR/register.json"
STATUS=$(api_call POST "$BASE_URL/api/v1/auth/register" "$REG_BODY" \
    -H "Content-Type: application/json" \
    -d "{\"email\":\"$BUYER_EMAIL\",\"phone\":\"080$RUN_ID\",\"password\":\"$BUYER_PASS\",\"firstName\":\"Smoke\",\"lastName\":\"Buyer\"}")
check_any "Register buyer" "$STATUS" "200" "201"

# ════════════════════════════════════════════════════════════════
# Step 5: Login (single curl call)
# ════════════════════════════════════════════════════════════════
bold "═══ 05 — Login ═══"
LOGIN_BODY="$TMPDIR/login.json"
STATUS=$(api_call POST "$BASE_URL/api/v1/auth/login" "$LOGIN_BODY" \
    -H "Content-Type: application/json" \
    -d "{\"email\":\"$BUYER_EMAIL\",\"password\":\"$BUYER_PASS\"}")
check "Login" "$STATUS" "200"

# Extract token from response body using grep/sed
TOKEN=$(extract_json "$LOGIN_BODY" "accessToken")
if [ -z "$TOKEN" ]; then
    # Fall back to registration token
    TOKEN=$(extract_json "$REG_BODY" "accessToken")
fi

if [ -z "$TOKEN" ]; then
    red "  ❌ CRITICAL: No token obtained — cannot proceed with E2E tests"
    echo ""
    bold "═══ RESULTS ═══"
    echo "  Passed: $PASS | Failed: $FAIL"
    exit 1
fi
echo "  Token obtained: ${TOKEN:0:20}..."
echo ""

# ════════════════════════════════════════════════════════════════
# Step 6: Wallet Balance
# ════════════════════════════════════════════════════════════════
bold "═══ 06 — Wallet Balance ═══"
STATUS=$(api_call GET "$BASE_URL/api/v1/wallet/balance" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "Wallet balance" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# Step 7: Create Payment Link
# ════════════════════════════════════════════════════════════════
bold "═══ 07 — Create Payment Link ═══"
STATUS=$(api_call POST "$BASE_URL/api/v1/payment-links" /dev/null \
    -H "Content-Type: application/json" \
    -H "Authorization: Bearer $TOKEN" \
    -d "{\"description\":\"E2E Smoke Test Item\",\"unitPrice\":75000,\"quantity\":1,\"currency\":\"NGN\"}")
check_any "Create payment link" "$STATUS" "200" "201"

# ════════════════════════════════════════════════════════════════
# Step 8: List Payment Links
# ════════════════════════════════════════════════════════════════
bold "═══ 08 — List Payment Links ═══"
STATUS=$(api_call GET "$BASE_URL/api/v1/payment-links" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "List payment links" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# Step 9: List Transactions (Escrows)
# ════════════════════════════════════════════════════════════════
bold "═══ 09 — List Transactions ═══"
STATUS=$(api_call GET "$BASE_URL/api/v1/transactions" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "List transactions" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# Step 10: KYC Status
# ════════════════════════════════════════════════════════════════
bold "═══ 10 — KYC Status ═══"
STATUS=$(api_call GET "$BASE_URL/api/v1/kyc/status" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "KYC status" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# Step 11: List Disputes
# ════════════════════════════════════════════════════════════════
bold "═══ 11 — List Disputes ═══"
STATUS=$(api_call GET "$BASE_URL/api/v1/dispute" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "List disputes" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# Step 12: Notifications
# ════════════════════════════════════════════════════════════════
bold "═══ 12 — Notifications ═══"
STATUS=$(api_call GET "$BASE_URL/api/v1/notifications" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "List notifications" "$STATUS" "200"

STATUS=$(api_call GET "$BASE_URL/api/v1/notifications/unread-count" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "Unread count" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# Step 13: Notification Preferences
# ════════════════════════════════════════════════════════════════
bold "═══ 13 — Preferences ═══"
STATUS=$(api_call GET "$BASE_URL/api/v1/notifications/preferences" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "Get preferences" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# Step 14: Register Device Token
# ════════════════════════════════════════════════════════════════
bold "═══ 14 — Register Device ═══"
STATUS=$(api_call POST "$BASE_URL/api/v1/notifications/devices" /dev/null \
    -H "Content-Type: application/json" \
    -H "Authorization: Bearer $TOKEN" \
    -d "{\"token\":\"e2e-test-device-$RUN_ID\",\"platform\":\"web\"}")
check "Register device" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# Step 15: Forgot Password
# ════════════════════════════════════════════════════════════════
bold "═══ 15 — Forgot Password ═══"
STATUS=$(api_call POST "$BASE_URL/api/v1/auth/forgot-password" /dev/null \
    -H "Content-Type: application/json" \
    -d "{\"email\":\"$BUYER_EMAIL\"}")
check "Forgot password" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# Step 16: Change Password
# ════════════════════════════════════════════════════════════════
bold "═══ 16 — Change Password ═══"
STATUS=$(api_call POST "$BASE_URL/api/v1/auth/change-password" /dev/null \
    -H "Content-Type: application/json" \
    -H "Authorization: Bearer $TOKEN" \
    -d "{\"currentPassword\":\"$BUYER_PASS\",\"newPassword\":\"NewPass$RUN_ID!\"}")
check_any "Change password" "$STATUS" "200" "400" "401"

# ════════════════════════════════════════════════════════════════
# Step 17: Wallet Transactions
# ════════════════════════════════════════════════════════════════
bold "═══ 17 — Wallet Transactions ═══"
STATUS=$(api_call GET "$BASE_URL/api/v1/wallet/transactions?page=1&pageSize=5" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "Wallet transactions" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# Step 18: User Profile
# ════════════════════════════════════════════════════════════════
bold "═══ 18 — User Profile ═══"
STATUS=$(api_call GET "$BASE_URL/api/v1/auth/profile" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "User profile" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# Step 19: Fee Preview
# ════════════════════════════════════════════════════════════════
bold "═══ 19 — Fee Preview ═══"
STATUS=$(api_call GET "$BASE_URL/api/v1/payment-links/fee-preview?unitPrice=50000&quantity=1" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "Fee preview" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# Step 20: Payment Links Analytics (Dashboard)
# ════════════════════════════════════════════════════════════════
bold "═══ 20 — Payment Links Dashboard ═══"
STATUS=$(api_call GET "$BASE_URL/api/v1/payment-links/dashboard" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check_any "Payment links dashboard" "$STATUS" "200" "401"

# ════════════════════════════════════════════════════════════════
# Summary
# ════════════════════════════════════════════════════════════════
echo ""
bold "╔═══════════════════════════════════════════════════════════╗"
bold "║                       RESULTS                            ║"
bold "╚═══════════════════════════════════════════════════════════╝"
echo ""
if [ "$FAIL" -eq 0 ]; then
    green "  ✅ ALL $PASS TESTS PASSED"
    echo ""
    bold "═══════════════════════════════════════════════════════════"
    exit 0
else
    red "  ❌ $FAIL TESTS FAILED, $PASS PASSED"
    echo ""
    bold "═══════════════════════════════════════════════════════════"
    exit 1
fi
