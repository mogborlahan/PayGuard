#!/bin/bash
# PayGuard — End-to-End Funding Test
# Tests: user registration → KYC → escrow creation → funding
set -e

BASE="http://localhost:5105/api/v1"
# Store tokens in variables
BUYER_TOKEN=""
SELLER_TOKEN=""

echo "============================================"
echo "  PayGuard E2E Funding Test"
echo "============================================"
echo ""

# ─────────────────────────────────────────────────
# Step 1: Register Buyer via multi-step NIN flow
# ─────────────────────────────────────────────────
echo "[1/8] Registering Buyer (multi-step NIN flow)..."
# Step 1a: Register with NIN
REG_RESULT=$(curl -s -X POST "$BASE/auth/register" \
  -H "Content-Type: application/json" \
  -d '{"nin":"91234567891"}')
REG_TOKEN=$(echo "$REG_RESULT" | grep -o '"registrationToken":"[^"]*"' | cut -d'"' -f4)
echo "  Registration token: ${REG_TOKEN:0:20}..."

# Step 1b: Set email
curl -s -X POST "$BASE/auth/set-email" \
  -H "Content-Type: application/json" \
  -d "{\"registrationToken\":\"$REG_TOKEN\",\"email\":\"buyer@payguard.com\"}" > /dev/null
echo "  Email set: buyer@payguard.com"

# Step 1c: Verify email (mock OTP: 1111)
curl -s -X POST "$BASE/auth/verify-email" \
  -H "Content-Type: application/json" \
  -d '{"email":"buyer@payguard.com","otp":"1111"}' > /dev/null
echo "  Email verified"

# Step 1d: Set phone
curl -s -X POST "$BASE/auth/set-phone" \
  -H "Content-Type: application/json" \
  -d "{\"registrationToken\":\"$REG_TOKEN\",\"phone\":\"+2348010000001\"}" > /dev/null
echo "  Phone set: +2348010000001"

# Step 1e: Verify phone (mock OTP: 1111)
curl -s -X POST "$BASE/auth/verify-phone" \
  -H "Content-Type: application/json" \
  -d '{"phone":"+2348010000001","otp":"1111"}' > /dev/null
echo "  Phone verified"

# Step 1f: Setup credentials
CRED_RESULT=$(curl -s -X POST "$BASE/auth/setup-credentials" \
  -H "Content-Type: application/json" \
  -d "{\"registrationToken\":\"$REG_TOKEN\",\"password\":\"Test@123\",\"username\":\"buyer_alice\"}")
BUYER_TOKEN=$(echo "$CRED_RESULT" | grep -o '"accessToken":"[^"]*"' | cut -d'"' -f4)
echo "  Credentials set, logged in as buyer_alice"
echo ""

# ─────────────────────────────────────────────────
# Step 2: Register Seller via multi-step NIN flow
# ─────────────────────────────────────────────────
echo "[2/8] Registering Seller (multi-step NIN flow)..."
REG_RESULT=$(curl -s -X POST "$BASE/auth/register" \
  -H "Content-Type: application/json" \
  -d '{"nin":"91234567892"}')
REG_TOKEN=$(echo "$REG_RESULT" | grep -o '"registrationToken":"[^"]*"' | cut -d'"' -f4)
echo "  Registration token: ${REG_TOKEN:0:20}..."

curl -s -X POST "$BASE/auth/set-email" \
  -H "Content-Type: application/json" \
  -d "{\"registrationToken\":\"$REG_TOKEN\",\"email\":\"seller@payguard.com\"}" > /dev/null
echo "  Email set: seller@payguard.com"

curl -s -X POST "$BASE/auth/verify-email" \
  -H "Content-Type: application/json" \
  -d '{"email":"seller@payguard.com","otp":"1111"}' > /dev/null
echo "  Email verified"

curl -s -X POST "$BASE/auth/set-phone" \
  -H "Content-Type: application/json" \
  -d "{\"registrationToken\":\"$REG_TOKEN\",\"phone\":\"+2348010000002\"}" > /dev/null
echo "  Phone set: +2348010000002"

curl -s -X POST "$BASE/auth/verify-phone" \
  -H "Content-Type: application/json" \
  -d '{"phone":"+2348010000002","otp":"1111"}' > /dev/null
echo "  Phone verified"

CRED_RESULT=$(curl -s -X POST "$BASE/auth/setup-credentials" \
  -H "Content-Type: application/json" \
  -d "{\"registrationToken\":\"$REG_TOKEN\",\"password\":\"Test@123\",\"username\":\"seller_bob\"}")
SELLER_TOKEN=$(echo "$CRED_RESULT" | grep -o '"accessToken":"[^"]*"' | cut -d'"' -f4)
echo "  Credentials set, logged in as seller_bob"
echo ""

# ─────────────────────────────────────────────────
# Step 3: Check profiles
# ─────────────────────────────────────────────────
echo "[3/8] Checking user profiles..."
echo "  Buyer profile:"
curl -s -X GET "$BASE/auth/profile" -H "Authorization: Bearer $BUYER_TOKEN" | head -c 200
echo ""
echo "  Seller profile:"
curl -s -X GET "$BASE/auth/profile" -H "Authorization: Bearer $SELLER_TOKEN" | head -c 200
echo ""
echo ""

# ─────────────────────────────────────────────────
# Step 4: Check KYC status
# ─────────────────────────────────────────────────
echo "[4/8] Checking KYC status..."
echo "  Buyer KYC:"
curl -s -X GET "$BASE/kyc/status" -H "Authorization: Bearer $BUYER_TOKEN" | head -c 200
echo ""
echo "  Seller KYC:"
curl -s -X GET "$BASE/kyc/status" -H "Authorization: Bearer $SELLER_TOKEN" | head -c 200
echo ""
echo ""

# ─────────────────────────────────────────────────
# Step 5: Get user IDs from profiles
# ─────────────────────────────────────────────────
echo "[5/8] Extracting user IDs..."
BUYER_PROFILE=$(curl -s -X GET "$BASE/auth/profile" -H "Authorization: Bearer $BUYER_TOKEN")
BUYER_ID=$(echo "$BUYER_PROFILE" | grep -o '"userId":"[^"]*"' | cut -d'"' -f4)
BUYER_ESCROW_ID=$(echo "$BUYER_PROFILE" | grep -o '"escrowId":"[^"]*"' | cut -d'"' -f4)
echo "  Buyer ID: $BUYER_ID"
echo "  Buyer EscrowId: $BUYER_ESCROW_ID"

SELLER_PROFILE=$(curl -s -X GET "$BASE/auth/profile" -H "Authorization: Bearer $SELLER_TOKEN")
SELLER_ID=$(echo "$SELLER_PROFILE" | grep -o '"userId":"[^"]*"' | cut -d'"' -f4)
SELLER_ESCROW_ID=$(echo "$SELLER_PROFILE" | grep -o '"escrowId":"[^"]*"' | cut -d'"' -f4)
echo "  Seller ID: $SELLER_ID"
echo "  Seller EscrowId: $SELLER_ESCROW_ID"
echo ""

# ─────────────────────────────────────────────────
# Step 6: Complete KYC (submit documents + verify)
# ─────────────────────────────────────────────────
echo "[6/8] Completing KYC for both users..."

# Switch to seller role for seller operations
echo "  Submitting KYC document for seller..."
curl -s -X POST "$BASE/kyc/documents" \
  -H "Authorization: Bearer $SELLER_TOKEN" \
  -H "Content-Type: application/json" \
  -d '{"documentType":"NIN","documentNumber":"91234567892","issuingCountry":"NG"}' > /dev/null

echo "  Submitting KYC document for buyer..."
curl -s -X POST "$BASE/kyc/documents" \
  -H "Authorization: Bearer $BUYER_TOKEN" \
  -H "Content-Type: application/json" \
  -d '{"documentType":"NIN","documentNumber":"91234567891","issuingCountry":"NG"}' > /dev/null

echo "  KYC submitted (mock mode auto-approves)"
echo ""

# ─────────────────────────────────────────────────
# Step 7: Create Escrow Transaction
# ─────────────────────────────────────────────────
echo "[7/8] Creating escrow transaction..."
CREATE_RESULT=$(curl -s -X POST "$BASE/escrow" \
  -H "Authorization: Bearer $SELLER_TOKEN" \
  -H "Content-Type: application/json" \
  -d "{\"buyerId\":\"$BUYER_ID\",\"amount\":50000,\"currency\":\"NGN\",\"description\":\"Test item - iPhone 14\",\"timelineDays\":7}")
echo "  Create result: $CREATE_RESULT"
TXN_ID=$(echo "$CREATE_RESULT" | grep -o '"id":"[^"]*"' | head -1 | cut -d'"' -f4)
echo "  Transaction ID: $TXN_ID"
echo ""

# ─────────────────────────────────────────────────
# Step 8: Fund Escrow Transaction
# ─────────────────────────────────────────────────
echo "[8/8] Funding escrow transaction..."
FUND_RESULT=$(curl -s -X POST "$BASE/transactions/$TXN_ID/fund" \
  -H "Authorization: Bearer $BUYER_TOKEN")
echo "  Fund result: $FUND_RESULT"
echo ""

# Check status
echo "============================================"
echo "  RESULT CHECK"
echo "============================================"
if echo "$FUND_RESULT" | grep -q "funded\|success\|successful"; then
  echo "  ✅ FUNDING SUCCESSFUL!"
else
  echo "  ❌ FUNDING FAILED"
fi
echo ""

# Also try via the transactions controller
echo "  Transaction status:"
curl -s -X GET "$BASE/transactions" \
  -H "Authorization: Bearer $SELLER_TOKEN" | head -c 500
echo ""
echo ""
echo "============================================"
echo "  End-to-End Test Complete"
echo "============================================"
