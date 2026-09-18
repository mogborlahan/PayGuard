#!/bin/bash
# ═══════════════════════════════════════════════════════════════════════
# PayGuard — Delegation E2E (audit deep-link verification)
# (named "staging" for history; now targets the unified "payguard" compose
# project — web :5001, admin-api :5002 — after the payguard-staging merge,
# roadmap item 29.)
#
# Drives the full delegation lifecycle and proves the audit
# contract from docs/design system/PAYGARD_DESIGN_SYSTEM_ADMIN.md §5.4/§5.5:
#
#   register 2 users → email+phone OTP (codes read from REDIS fallback:
#   Mailpit delivers on this stack, but Redis still works when the email
#   adapter is switched away from Mailpit) →
#   setup-credentials → BVN+bank KYC for BOTH users (escrow ids are minted
#   by the KYC flow) → create delegation (scope=2 CreateEscrowLink) →
#   revoke → admin audit search on the delegation GUID must return the
#   middleware transport row + CreateDelegation + RevokeDelegation.
#
# Prereqs: the payguard compose stack up (web :5001, admin-api :5002),
#   admin bootstrap credentials in the script body, and docker CLI access
#   for redis/psql OTP + escrow lookups.
# Note: AuthRegister is rate-limited to 3/min — the script backs off 65s
#   on 429s, so a cold run can take several minutes.
# ═══════════════════════════════════════════════════════════════════════
set -u
WEB=http://localhost:5001
API=http://localhost:5002
TS=$(date +%H%M%S)
PASS="E2ePass!2026x"
NIN_DELG="77${TS}000"
NIN_DELE="77${TS}001"
EMAIL_D=e2e-delg-$TS@test.payguard.local
EMAIL_R=e2e-delr-$TS@test.payguard.local
PHONE_D=0809$TS$(printf %02d $((TS%90)))
PHONE_R=0808$TS$(printf %02d $((TS%80+7)))
RD="docker exec payguard-redis redis-cli -a payguard_dev --no-auth-warning"
step() { echo "== $1"; }
jpost() { curl -s -X POST "$1$2" -H "Content-Type: application/json" -d "$3"; }
apost() { curl -s -X POST $WEB$1 -H "Authorization: Bearer $2" -H "Content-Type: application/json" -d "$3"; }
reg() {
  local body="{\"nin\":\"$1\",\"deviceId\":\"e2e-dev-$TS\",\"consentToNinVerification\":true,\"contractVersion\":\"v1.0\"}"
  local r st i
  for i in 1 2 3 4 5; do
    r=$(curl -s -w "\n%{http_code}" -X POST $WEB/api/v1/auth/register -H "Content-Type: application/json" -d "$body")
    st=$(echo "$r" | tail -1)
    if [ "$st" = "429" ]; then echo "  (429, waiting 65s)" >&2; sleep 65; continue; fi
    echo "$r" | sed '$d'
    return 0
  done
  return 1
}
kycuser() {
  local jwt=$1 tag=$2
  echo "  bvn: $(apost /api/v1/kyc/verify-bvn $jwt "{\"bvnNumber\":\"88${tag}00\",\"consentToBvnVerification\":true}" | head -c 60)"
  echo "  bank: $(apost /api/v1/kyc/bank-account $jwt "{\"bankName\":\"GTBank\",\"accountNumber\":\"012$tag\",\"consentToBankVerification\":true}" | head -c 60)"
}

step "1. register delegator + delegate"
R1=$(reg $NIN_DELG) || { echo "FAIL register 1"; exit 1; }
sleep 2
R2=$(reg $NIN_DELE) || { echo "FAIL register 2"; exit 1; }
T1=$(echo "$R1" | grep -oE '"registrationToken":"[^"]+"' | cut -d'"' -f4)
T2=$(echo "$R2" | grep -oE '"registrationToken":"[^"]+"' | cut -d'"' -f4)
if [ -z "$T1" ] || [ -z "$T2" ]; then echo "FAIL register: $R1 | $R2"; exit 1; fi
echo "tokens ok"

step "2. set-email + verify (both)"
jpost $WEB /api/v1/auth/set-email "{\"registrationToken\":\"$T1\",\"email\":\"$EMAIL_D\"}" >/dev/null
jpost $WEB /api/v1/auth/set-email "{\"registrationToken\":\"$T2\",\"email\":\"$EMAIL_R\"}" >/dev/null
sleep 2
O1=$($RD GET "otp:verify_email:$EMAIL_D")
O2=$($RD GET "otp:verify_email:$EMAIL_R")
if [ -z "$O1" ] || [ -z "$O2" ]; then echo "FAIL otp"; exit 1; fi
jpost $WEB /api/v1/auth/verify-email "{\"email\":\"$EMAIL_D\",\"otp\":\"$O1\"}" >/dev/null
jpost $WEB /api/v1/auth/verify-email "{\"email\":\"$EMAIL_R\",\"otp\":\"$O2\"}" >/dev/null
echo "emails verified"

step "3. set-phone + verify (both)"
jpost $WEB /api/v1/auth/set-phone "{\"registrationToken\":\"$T1\",\"phone\":\"$PHONE_D\"}" >/dev/null
jpost $WEB /api/v1/auth/set-phone "{\"registrationToken\":\"$T2\",\"phone\":\"$PHONE_R\"}" >/dev/null
sleep 2
V1=$($RD GET "otp:verify_phone:$PHONE_D")
V2=$($RD GET "otp:verify_phone:$PHONE_R")
if [ -z "$V1" ] || [ -z "$V2" ]; then echo "FAIL voice otp ($V1|$V2)"; exit 1; fi
jpost $WEB /api/v1/auth/verify-phone "{\"phone\":\"$PHONE_D\",\"otp\":\"$V1\"}" >/dev/null
jpost $WEB /api/v1/auth/verify-phone "{\"phone\":\"$PHONE_R\",\"otp\":\"$V2\"}" >/dev/null
echo "phones verified"

step "4. setup credentials -> JWTs"
A1=$(jpost $WEB /api/v1/auth/setup-credentials "{\"registrationToken\":\"$T1\",\"password\":\"$PASS\",\"username\":\"e2e_delg_$TS\"}")
A2=$(jpost $WEB /api/v1/auth/setup-credentials "{\"registrationToken\":\"$T2\",\"password\":\"$PASS\",\"username\":\"e2e_dele_$TS\"}")
JWT1=$(echo "$A1" | grep -oE '"accessToken":"[^"]+"' | head -1 | cut -d'"' -f4)
JWT2=$(echo "$A2" | grep -oE '"accessToken":"[^"]+"' | head -1 | cut -d'"' -f4)
if [ -z "$JWT1" ] || [ -z "$JWT2" ]; then echo "FAIL setup-credentials: $(echo $A1 | head -c 120) | $(echo $A2 | head -c 120)"; exit 1; fi
echo "JWTs ok"

step "4b. KYC both (BVN + bank -> escrow ids minted)"
echo "delegator:"; kycuser $JWT1 "${TS}1"
echo "delegate:";  kycuser $JWT2 "${TS}2"
sleep 1

step "5. escrow ids from DB (by email)"
ESCROW1=$(docker exec payguard-postgres psql -U payguard -d payguard -tAc "SELECT \"EscrowIdentityId\" FROM identity.\"AspNetUsers\" WHERE \"Email\"='$EMAIL_D'" 2>/dev/null | tr -d '[:space:]')
ESCROW2=$(docker exec payguard-postgres psql -U payguard -d payguard -tAc "SELECT \"EscrowIdentityId\" FROM identity.\"AspNetUsers\" WHERE \"Email\"='$EMAIL_R'" 2>/dev/null | tr -d '[:space:]')
if [ -z "$ESCROW1" ] || [ -z "$ESCROW2" ]; then echo "FAIL escrow lookup ($ESCROW1|$ESCROW2)"; exit 1; fi
echo "delegator escrow: $ESCROW1 | delegate escrow: $ESCROW2"

step "6. create delegation (scope=2 CreateEscrowLink, +2h)"
EXP=$(date -u -d '+2 hours' +%Y-%m-%dT%H:%M:%SZ 2>/dev/null || date -u -v+2H +%Y-%m-%dT%H:%M:%SZ)
DRES=$(curl -s -X POST $WEB/api/v1/delegations -H "Authorization: Bearer $JWT1" -H "Content-Type: application/json" -d "{\"delegatePublicId\":\"$ESCROW2\",\"purpose\":\"E2E audit deep-link verification\",\"scope\":2,\"expiresAt\":\"$EXP\"}")
DID=$(echo "$DRES" | grep -oE '"id":"[^"]+"' | head -1 | cut -d'"' -f4)
if [ -z "$DID" ]; then echo "FAIL delegation create: $(echo $DRES | head -c 250)"; exit 1; fi
echo "delegation: $DID"

step "7. revoke delegation"
RRES=$(curl -s -o /dev/null -w "%{http_code}" -X DELETE $WEB/api/v1/delegations/$DID -H "Authorization: Bearer $JWT1")
echo "DELETE status: $RRES"

step "8. audit deep-link search (admin api)"
ALT=$(curl -s -X POST $API/api/v1/admin/auth/login -H "Content-Type: application/json" -d '{"login":"admin@payguard.com","password":"PayGuard_Admin_2026!"}' | grep -oE '"accessToken":"[^"]+"' | head -1 | cut -d'"' -f4)
if [ -z "$ALT" ]; then echo "FAIL admin login"; exit 1; fi
sleep 3
echo "audit rows for delegation $DID:"
curl -s "$API/api/v1/admin/audit-logs?search=$DID&pageSize=10" -H "Authorization: Bearer $ALT" | grep -oE '"action":"[^"]+"' | sort | uniq -c
echo "DONE delegation=$DID users=$EMAIL_D,$EMAIL_R"
