#!/usr/bin/env bash
# PayGuard E2E Smoke Test
# Happy path over the live API: health → registration (NIN → email → phone → credentials) →
# KYC → login → role switch → payment links → escrow lists → notifications → profile.
#
# Usage: bash scripts/e2e-smoke-test.sh [base_url]
#   base_url defaults to http://localhost:5001
#   ADMIN_PASSWORD=<admin pw> auto-deletes the smoke account at the end (audited endpoint).
#   E2E_KEEP_USERS=1 keeps it behind for inspection.
# Requires: curl, bash 4+, a backend with mock providers enabled (the docker compose stack,
#   or CI) so the OTP code 111111 and the mock KYC/payment adapters are available.
#
# Why this was rewritten: it posted the pre-NIN single-request registration payload
# ({email, phone, password, …}) and logged in with `email`, both of which the API has rejected
# for several release cycles, so it failed at step 4 and never reached its later checks. The
# later checks had also drifted — the wallet endpoints no longer exist, `/api/v1/transactions`
# is `/api/v1/escrow`, `/notifications/devices` is gone, and `payment-links/dashboard` is
# `payment-links/analytics`. It now follows the real six-step registration and only calls
# routes that exist.
#
# Registration contract:
#   1. POST /auth/register            {nin, consentToNinVerification, contractVersion}  → registrationToken
#   2. POST /auth/set-email           {registrationToken, email}                        → OTP sent
#   3. POST /auth/verify-email        {email, otp}
#   4. POST /auth/set-phone           {registrationToken, phone}                        → OTP sent
#   5. POST /auth/verify-phone        {phone, otp}
#   6. POST /auth/setup-credentials   {registrationToken, username, password}           → JWT
# Accounts are device-bound, so the deviceId used at registration must be reused at login.
# Login mints the Buyer role, so the seller-only checks run after a role switch.
set -euo pipefail

BASE_URL="${1:-http://localhost:5001}"
ADMIN_URL="${ADMIN_URL:-http://localhost:5002}"
ADMIN_PASSWORD="${ADMIN_PASSWORD:-}"
PASS=0
FAIL=0
RUN_ID=$(date +%s)
TS=$(printf '%06d' $((RUN_ID % 1000000)))
BUYER_EMAIL="smoke-${RUN_ID}@test.payguard.local"
BUYER_PASS="SmokeTest@123#Secure"
BUYER_NIN="77${TS}100"
BUYER_BVN="88${TS}100"
BUYER_PHONE="080${TS}1"
BUYER_ACCOUNT="012${TS}1"
BUYER_USERNAME="smoke_${TS}"
DEVICE_ID="smoke-device-${RUN_ID}"
MOCK_OTP="111111"
CONTRACT_VERSION="v1.0"
TMPDIR=$(mktemp -d)

trap 'rm -rf "$TMPDIR"; report' EXIT

green() { echo -e "\033[32m$1\033[0m"; }
red()   { echo -e "\033[31m$1\033[0m"; }
bold()  { echo -e "\033[1m$1\033[0m"; }

api_call() {
    local method="$1" url="$2" outfile="$3"
    shift 3
    local status
    status=$(curl -s -o "$outfile" -w "%{http_code}" -X "$method" "$url" "$@")
    echo "$status"
}

# PayGuard.Web rate-limits the auth surface per client: Auth 10/min (the whole AuthController,
# including /auth/profile), AuthRegister 3/min, AuthLogin 5/min — sliding windows with
# QueueLimit 0, so a burst is rejected rather than queued. A cold smoke run issues ~10 auth
# calls, so wait the window out instead of reporting the limiter as a product failure.
# Progress goes to stderr because this function's stdout is the captured status code.
api_call_auth() {
    local method="$1" url="$2" outfile="$3"
    shift 3
    local status attempt=0
    status=$(api_call "$method" "$url" "$outfile" "$@")
    while [ "$status" = "429" ] && [ "$attempt" -lt 4 ]; do
        attempt=$((attempt + 1))
        echo "  ⏳ $url rate limited (429), waiting 65s [$attempt/4]" >&2
        sleep 65
        status=$(api_call "$method" "$url" "$outfile" "$@")
    done
    echo "$status"
}

# Extract a JSON string value using grep/sed (no python needed).
# `|| true` matters: a key that is absent must yield an empty string, not a non-zero status. Under
# `set -euo pipefail` the previous form aborted the entire run here the moment a response lacked the
# field — the caller's own "is it empty?" branch never ran, and because the report was only reached
# at the end of the file, a failed run could exit with no tally and no explanation at all.
extract_json() {
    local file="$1" key="$2"
    grep -o "\"${key}\":\"[^\"]*\"" "$file" 2>/dev/null | head -1 | sed "s/\"${key}\":\"//;s/\"//" || true
}

# Prints the tally. Called from an EXIT trap so a result is reported even when the script aborts
# early — a test runner that can die without saying how many checks passed is worse than useless.
REPORTED=0
report() {
    if [ "$REPORTED" = "1" ]; then return 0; fi
    REPORTED=1
    echo ""
    bold "╔═══════════════════════════════════════════════════════════╗"
    bold "║                       RESULTS                            ║"
    bold "╚═══════════════════════════════════════════════════════════╝"
    echo ""
    if [ "$FAIL" -eq 0 ]; then
        green "  ✅ ALL $PASS TESTS PASSED"
    else
        red "  ❌ $FAIL TESTS FAILED, $PASS PASSED"
    fi
    echo ""
    bold "═══════════════════════════════════════════════════════════"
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

# A 200 with an empty body still breaks the next step, so the value is checked too.
check_value() {
    local name="$1" value="$2"
    if [ -n "$value" ]; then
        green "  ✅ $name"
        PASS=$((PASS + 1))
    else
        red "  ❌ $name (empty)"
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
bold "═══ 01 — Health Check ═══"
STATUS=$(api_call GET "$BASE_URL/api/health" /dev/null)
check "Health endpoint" "$STATUS" "200"

bold "═══ 02 — Health Ready ═══"
STATUS=$(api_call GET "$BASE_URL/api/health/ready" /dev/null)
check_any "Health ready" "$STATUS" "200" "503"

bold "═══ 03 — Swagger ═══"
STATUS=$(api_call GET "$BASE_URL/swagger/v1/swagger.json" /dev/null)
check "Swagger endpoints" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# 04: Registration step 1 — NIN + consent + contract version
# ════════════════════════════════════════════════════════════════
bold "═══ 04 — Register (NIN + consent + contract) ═══"
REG_BODY="$TMPDIR/register.json"
STATUS=$(api_call_auth POST "$BASE_URL/api/v1/auth/register" "$REG_BODY" \
    -H "Content-Type: application/json" \
    -d "{\"nin\":\"$BUYER_NIN\",\"deviceId\":\"$DEVICE_ID\",\"consentToNinVerification\":true,\"contractVersion\":\"$CONTRACT_VERSION\"}")
check "Register (NIN accepted)" "$STATUS" "200"
REG_TOKEN=$(extract_json "$REG_BODY" "registrationToken")
check_value "Registration token issued" "$REG_TOKEN"

if [ -z "$REG_TOKEN" ]; then
    red "  ❌ CRITICAL: no registration token — the rest of the registration flow cannot run"
    echo ""
    bold "═══ RESULTS ═══"
    echo "  Passed: $PASS | Failed: $FAIL"
    exit 1
fi

# ════════════════════════════════════════════════════════════════
# 05-06: Registration steps 2-5 — email and phone OTPs
# ════════════════════════════════════════════════════════════════
bold "═══ 05 — Verify Email ═══"
STATUS=$(api_call_auth POST "$BASE_URL/api/v1/auth/set-email" /dev/null \
    -H "Content-Type: application/json" \
    -d "{\"registrationToken\":\"$REG_TOKEN\",\"email\":\"$BUYER_EMAIL\"}")
check "Set email" "$STATUS" "200"

STATUS=$(api_call_auth POST "$BASE_URL/api/v1/auth/verify-email" /dev/null \
    -H "Content-Type: application/json" \
    -d "{\"email\":\"$BUYER_EMAIL\",\"otp\":\"$MOCK_OTP\"}")
check "Verify email (mock OTP)" "$STATUS" "200"

bold "═══ 06 — Verify Phone ═══"
STATUS=$(api_call_auth POST "$BASE_URL/api/v1/auth/set-phone" /dev/null \
    -H "Content-Type: application/json" \
    -d "{\"registrationToken\":\"$REG_TOKEN\",\"phone\":\"$BUYER_PHONE\"}")
check "Set phone" "$STATUS" "200"

STATUS=$(api_call_auth POST "$BASE_URL/api/v1/auth/verify-phone" /dev/null \
    -H "Content-Type: application/json" \
    -d "{\"phone\":\"$BUYER_PHONE\",\"otp\":\"$MOCK_OTP\"}")
check "Verify phone (mock OTP)" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# 07-08: Registration step 6 — credentials, then a device-bound login
# ════════════════════════════════════════════════════════════════
bold "═══ 07 — Set Credentials ═══"
CREDS_BODY="$TMPDIR/credentials.json"
STATUS=$(api_call_auth POST "$BASE_URL/api/v1/auth/setup-credentials" "$CREDS_BODY" \
    -H "Content-Type: application/json" \
    -d "{\"registrationToken\":\"$REG_TOKEN\",\"username\":\"$BUYER_USERNAME\",\"password\":\"$BUYER_PASS\",\"deviceId\":\"$DEVICE_ID\"}")
check "Setup credentials" "$STATUS" "200"

bold "═══ 08 — Login ═══"
LOGIN_BODY="$TMPDIR/login.json"
STATUS=$(api_call_auth POST "$BASE_URL/api/v1/auth/login" "$LOGIN_BODY" \
    -H "Content-Type: application/json" \
    -d "{\"login\":\"$BUYER_EMAIL\",\"password\":\"$BUYER_PASS\",\"deviceId\":\"$DEVICE_ID\"}")
check "Login" "$STATUS" "200"

TOKEN=$(extract_json "$LOGIN_BODY" "accessToken")
[ -n "$TOKEN" ] || TOKEN=$(extract_json "$CREDS_BODY" "accessToken")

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
# 09: KYC — BVN + bank account; this is what mints the escrow identity
#     the payment-link endpoints key off.
# ════════════════════════════════════════════════════════════════
bold "═══ 09 — KYC (BVN + bank) ═══"
STATUS=$(api_call_auth POST "$BASE_URL/api/v1/kyc/verify-bvn" /dev/null \
    -H "Content-Type: application/json" \
    -H "Authorization: Bearer $TOKEN" \
    -d "{\"bvnNumber\":\"$BUYER_BVN\",\"consentToBvnVerification\":true}")
check "Verify BVN" "$STATUS" "200"

STATUS=$(api_call_auth POST "$BASE_URL/api/v1/kyc/bank-account" /dev/null \
    -H "Content-Type: application/json" \
    -H "Authorization: Bearer $TOKEN" \
    -d "{\"bankName\":\"GTBank\",\"accountNumber\":\"$BUYER_ACCOUNT\",\"consentToBankVerification\":true}")
check "Verify bank account" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# 10: Role switch — login mints Buyer; the create-link endpoint needs Seller
# ════════════════════════════════════════════════════════════════
bold "═══ 10 — Switch Role to Seller ═══"
SWITCH_BODY="$TMPDIR/switch.json"
STATUS=$(api_call_auth POST "$BASE_URL/api/v1/auth/switch-role" "$SWITCH_BODY" \
    -H "Content-Type: application/json" \
    -H "Authorization: Bearer $TOKEN" \
    -d "{\"role\":\"Seller\"}")
check "Switch role" "$STATUS" "200"
SELLER_TOKEN=$(extract_json "$SWITCH_BODY" "accessToken")
[ -n "$SELLER_TOKEN" ] && TOKEN="$SELLER_TOKEN"

# ════════════════════════════════════════════════════════════════
# 11: Create an Open payment link (no intended buyer, so no second account)
# ════════════════════════════════════════════════════════════════
bold "═══ 11 — Create Payment Link ═══"
LINK_BODY="$TMPDIR/link.json"
STATUS=$(api_call_auth POST "$BASE_URL/api/v1/payment-links" "$LINK_BODY" \
    -H "Content-Type: application/json" \
    -H "Authorization: Bearer $TOKEN" \
    -d "{\"description\":\"E2E Smoke Test Item\",\"detailedDescription\":\"Item created by the E2E smoke run to prove the payment-link surface responds.\",\"category\":\"Other\",\"quantity\":1,\"unitPrice\":75000,\"currency\":\"NGN\",\"linkType\":\"Open\"}")
check_any "Create payment link" "$STATUS" "200" "201"

# ════════════════════════════════════════════════════════════════
# 12: List payment links + fee preview + analytics
# ════════════════════════════════════════════════════════════════
bold "═══ 12 — Payment Links (list, fee preview, analytics) ═══"
STATUS=$(api_call GET "$BASE_URL/api/v1/payment-links" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "List payment links" "$STATUS" "200"

STATUS=$(api_call GET "$BASE_URL/api/v1/payment-links/fee-preview?unitPrice=50000&quantity=1" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "Fee preview" "$STATUS" "200"

STATUS=$(api_call GET "$BASE_URL/api/v1/payment-links/analytics" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check_any "Payment links analytics" "$STATUS" "200" "403"

# ════════════════════════════════════════════════════════════════
# 13: Escrow — the list, plus the buyer/seller views
# ════════════════════════════════════════════════════════════════
bold "═══ 13 — Escrow ═══"
STATUS=$(api_call GET "$BASE_URL/api/v1/escrow" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "List escrows" "$STATUS" "200"

STATUS=$(api_call GET "$BASE_URL/api/v1/escrow/buyer-transactions" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "Buyer transactions" "$STATUS" "200"

STATUS=$(api_call GET "$BASE_URL/api/v1/escrow/seller-transactions" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "Seller transactions" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# 14: KYC status + disputes
# ════════════════════════════════════════════════════════════════
bold "═══ 14 — KYC Status & Disputes ═══"
STATUS=$(api_call GET "$BASE_URL/api/v1/kyc/status" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "KYC status" "$STATUS" "200"

STATUS=$(api_call GET "$BASE_URL/api/v1/dispute" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "List disputes" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# 15: Notifications (list, unread count, preferences, digest)
# ════════════════════════════════════════════════════════════════
bold "═══ 15 — Notifications ═══"
STATUS=$(api_call GET "$BASE_URL/api/v1/notifications" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "List notifications" "$STATUS" "200"

STATUS=$(api_call GET "$BASE_URL/api/v1/notifications/unread-count" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "Unread count" "$STATUS" "200"

STATUS=$(api_call GET "$BASE_URL/api/v1/notifications/preferences" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "Get preferences" "$STATUS" "200"

STATUS=$(api_call GET "$BASE_URL/api/v1/notifications/digest" /dev/null \
    -H "Authorization: Bearer $TOKEN")
check "Notification digest" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# 16: Profile
# ════════════════════════════════════════════════════════════════
bold "═══ 16 — User Profile ═══"
PROFILE_BODY="$TMPDIR/profile.json"
STATUS=$(api_call_auth GET "$BASE_URL/api/v1/auth/profile" "$PROFILE_BODY" \
    -H "Authorization: Bearer $TOKEN")
check "User profile" "$STATUS" "200"
ESCROW_ID=$(extract_json "$PROFILE_BODY" "escrowId")
check_value "EscrowId minted by KYC" "$ESCROW_ID"

# ════════════════════════════════════════════════════════════════
# 17-18: Password flows
# ════════════════════════════════════════════════════════════════
bold "═══ 17 — Forgot Password ═══"
STATUS=$(api_call_auth POST "$BASE_URL/api/v1/auth/forgot-password" /dev/null \
    -H "Content-Type: application/json" \
    -d "{\"email\":\"$BUYER_EMAIL\"}")
check "Forgot password" "$STATUS" "200"

# change-password carries [RequireStepUp], which rejects an unaccompanied request with 401:
# the current password must also be presented in the X-Step-Up-Password header (the OTP route
# is POST /auth/step-up/initiate). Without the header this check can only ever see 401.
bold "═══ 18 — Change Password (step-up) ═══"
STATUS=$(api_call_auth POST "$BASE_URL/api/v1/auth/change-password" /dev/null \
    -H "Content-Type: application/json" \
    -H "Authorization: Bearer $TOKEN" \
    -H "X-Step-Up-Password: $BUYER_PASS" \
    -d "{\"currentPassword\":\"$BUYER_PASS\",\"newPassword\":\"NewPass${RUN_ID}!\"}")
check "Change password (with step-up)" "$STATUS" "200"

# ════════════════════════════════════════════════════════════════
# 19: Cleanup — delete the smoke account this run created (audited endpoint).
#     Skipped without ADMIN_PASSWORD, or when the bootstrap admin still has
#     mustChangePassword set (403), which gates the whole admin API.
# ════════════════════════════════════════════════════════════════
if [ -n "$ADMIN_PASSWORD" ] && [ "${E2E_KEEP_USERS:-0}" != "1" ]; then
    bold "═══ 19 — Cleanup ═══"
    ADMIN_BODY="$TMPDIR/admin.json"
    STATUS=$(api_call_auth POST "$ADMIN_URL/api/v1/admin/auth/login" "$ADMIN_BODY" \
        -H "Content-Type: application/json" \
        -d "{\"login\":\"admin@payguard.com\",\"password\":\"$ADMIN_PASSWORD\"}")
    ADMIN_TOKEN=$(extract_json "$ADMIN_BODY" "accessToken")
    # A cleanup that cannot run is counted as a failure, not a footnote: the account this run
    # created is left on a shared environment. Skipping cleanup is only acceptable when no admin
    # password was supplied at all, which is the documented default and takes the other branch.
    if [ "$STATUS" != "200" ] || [ -z "$ADMIN_TOKEN" ]; then
        red "  ❌ cleanup failed: admin login returned HTTP $STATUS — $BUYER_EMAIL left behind"
        FAIL=$((FAIL + 1))
    else
        USERS_BODY="$TMPDIR/users.json"
        STATUS=$(api_call GET "$ADMIN_URL/api/v1/admin/users?search=$BUYER_EMAIL&pageSize=5" "$USERS_BODY" \
            -H "Authorization: Bearer $ADMIN_TOKEN")
        if [ "$STATUS" != "200" ]; then
            red "  ❌ cleanup failed: user lookup returned HTTP $STATUS — $BUYER_EMAIL left behind"
            FAIL=$((FAIL + 1))
        else
            USER_ID=$(grep -o '"id":"[^"]*"' "$USERS_BODY" | head -1 | sed 's/"id":"//;s/"//')
            if [ -z "$USER_ID" ]; then
                echo "  · no account found for $BUYER_EMAIL"
            else
                STATUS=$(api_call DELETE "$ADMIN_URL/api/v1/admin/users/$USER_ID" /dev/null \
                    -H "Content-Type: application/json" \
                    -H "Authorization: Bearer $ADMIN_TOKEN" \
                    -d '{"reason":"e2e-smoke-test cleanup"}')
                check "Delete smoke account" "$STATUS" "200"
            fi
        fi
    fi
else
    echo ""
    echo "  Smoke account left behind: $BUYER_EMAIL (set ADMIN_PASSWORD to auto-delete)"
fi

# ════════════════════════════════════════════════════════════════
report
if [ "$FAIL" -eq 0 ]; then
    exit 0
else
    exit 1
fi
