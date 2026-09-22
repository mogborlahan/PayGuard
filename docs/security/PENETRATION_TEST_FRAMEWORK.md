# PayGuard — Penetration Test Framework

**Date:** August 24, 2026
**Scope:** Full platform — API, mobile app, admin portal, infrastructure
**Methodology:** OWASP Testing Guide v4.2 + PTES + NIST SP 800-115

---

## 1. Attack Surface Map

### External Attack Surface

```
┌─────────────────────────────────────────────────────────────┐
│                    INTERNET-FACING                          │
├─────────────────────────────────────────────────────────────┤
│                                                             │
│  ┌──────────────┐  ┌──────────────┐  ┌──────────────┐      │
│  │  User API    │  │  Admin API   │  │  Mobile App  │      │
│  │  :5001       │  │  :5002       │  │  (iOS/Android)│     │
│  └──────┬───────┘  └──────┬───────┘  └──────┬───────┘      │
│         │                 │                 │               │
│  ┌──────▼─────────────────▼─────────────────▼──────┐       │
│  │              Load Balancer / Reverse Proxy       │       │
│  └──────────────────────┬──────────────────────────┘       │
│                         │                                  │
│  ┌──────────────────────▼──────────────────────────┐       │
│  │              Kubernetes / Docker                 │       │
│  └──────────────────────┬──────────────────────────┘       │
│                         │                                  │
│  ┌──────────────────────▼──────────────────────────┐       │
│  │              Internal Services                   │       │
│  │  ┌─────────┐ ┌─────────┐ ┌─────────┐            │       │
│  │  │ Postgres│ │  Redis  │ │ RabbitMQ│            │       │
│  │  └─────────┘ └─────────┘ └─────────┘            │       │
│  └─────────────────────────────────────────────────┘       │
│                                                             │
└─────────────────────────────────────────────────────────────┘
```

### API Endpoints (Attack Targets)

| Endpoint | Auth | Rate Limit | Risk |
|---|---|---|---|
| `POST /api/v1/auth/register` | None | 3/min | Account enumeration, mass registration |
| `POST /api/v1/auth/login` | None | 5/min | Brute force, credential stuffing |
| `POST /api/v1/auth/forgot-password` | None | 3/5min | Email enumeration, OTP brute force |
| `POST /api/v1/auth/reset-password` | None | 5/5min | Password reset abuse |
| `POST /api/v1/escrow` | JWT | Global | Escrow manipulation |
| `POST /api/v1/payment-links` | JWT+Role | 20/min | Payment link abuse |
| `POST /api/v1/payments/webhook` | HMAC | 100/min | Webhook replay, signature bypass |
| `POST /api/v1/mock/*` | JWT+MockOnly | Global | Mock endpoint abuse (dev only) |
| `POST /api/v1/delivery/mock-enter-dtmf` | JWT+MockOnly | 30/min | DTMF injection (dev only) |
| `POST /api/delivery/ivr-webhook` | Provider signature (HMAC) | 100/min | Signature bypass, forged call outcome/DTMF, replay of a captured callback. Unversioned by design (configured in the telephony provider); **503** when no secret is configured — fail-closed, so an unsigned callback can never confirm a delivery |
| `GET /api/v1/admin/*` | JWT+Admin | 300/min | Admin API abuse |
| `POST /api/v1/admin/lockdown/toggle` | JWT+SuperAdmin | Global | Service disruption |

---

## 2. Test Scenarios

### 2.1 Authentication Testing

| Test ID | Scenario | Expected | How to Test |
|---|---|---|---|
| AUTH-01 | Brute force login | Account lockout after 5 attempts | `for i in {1..10}; do curl -X POST .../auth/login -d '{"login":"user@test.com","password":"wrong"}'; done` |
| AUTH-02 | JWT token forgery | Reject invalid signatures | Modify JWT payload, resend with original signature |
| AUTH-03 | JWT token expiry | Reject expired tokens | Use token past `exp` claim |
| AUTH-04 | Refresh token reuse | Full session revocation | Use same refresh token twice |
| AUTH-05 | Session fixation | New session on login | Verify JTI changes on each login |
| AUTH-06 | Password policy bypass | Reject weak passwords | Try `password`, `123456`, `a` |
| AUTH-07 | Admin bootstrap password | Force change on first login | Login with default credentials |
| AUTH-08 | OTP brute force | Rate limit + lockout | Submit 100 rapid OTP attempts |
| AUTH-09 | Token blacklist bypass | Reject blacklisted tokens | Logout, then use old access token |
| AUTH-10 | Role escalation | 403 on unauthorized role | Use Buyer token on Admin endpoint |

### 2.2 Authorization Testing

| Test ID | Scenario | Expected | How to Test |
|---|---|---|---|
| AUTHZ-01 | IDOR on transactions | 403 for other user's txn | Access `GET /escrow/{other-user-txn-id}` |
| AUTHZ-02 | IDOR on payment links | 403 for non-owner | Cancel another user's payment link |
| AUTHZ-03 | Admin privilege escalation | 403 for SupportAgent on SuperAdmin endpoint | Use SupportAgent token on kill-switch |
| AUTHZ-04 | Buyer lock bypass | 403 for non-locked buyer | Redeem payment link locked to different buyer |
| AUTHZ-05 | Mock endpoint in production | 404 in Production | Access `/api/mock/*` with Production env |

### 2.3 Input Validation Testing

| Test ID | Scenario | Expected | How to Test |
|---|---|---|---|
| INJ-01 | SQL injection | Parameterized queries reject | `' OR 1=1 --` in all text fields |
| INJ-02 | XSS in description | Input sanitization strips | `<script>alert(1)</script>` in transaction description |
| INJ-03 | XSS in toast messages | textContent rendering | Inject HTML in error responses |
| INJ-04 | Path traversal | No file access | `../../etc/passwd` in file upload fields |
| INJ-05 | JSON injection | Reject malformed JSON | Send `{"key": "value"` (truncated) |
| INJ-06 | Integer overflow | Clamp/reject | `Amount: 999999999999999999999` |
| INJ-07 | Null byte injection | Reject | `\0` in string fields |
| INJ-08 | LDAP injection | N/A (no LDAP) | N/A |
| INJ-09 | XML external entity | N/A (JSON API) | N/A |
| INJ-10 | Server-side request forgery | Reject internal URLs | `http://169.254.169.254/` in webhook URLs |

### 2.4 Business Logic Testing

| Test ID | Scenario | Expected | How to Test |
|---|---|---|---|
| BIZ-01 | Double-spend | Distributed lock prevents | Concurrent fund requests for same txn |
| BIZ-02 | Race condition on release | Lock serializes | Concurrent release requests |
| BIZ-03 | Negative amount | Reject | `Amount: -1000` |
| BIZ-04 | Zero amount | Reject | `Amount: 0` |
| BIZ-05 | Self-trading | Reject | Buyer == Seller on same txn |
| BIZ-06 | Fund after cancel | Reject | Fund a cancelled transaction |
| BIZ-07 | Release without delivery | Reject | Release funds without delivery confirmation |
| BIZ-08 | Delivery code bypass | Two-step required | Try to confirm delivery without code verification |
| BIZ-09 | Reissue limit bypass | Max 2 reissues | Reissue 3+ times |
| BIZ-10 | CBN volume limit bypass | Reject over limit | Create txn exceeding ₦2M without KYB |

### 2.5 Infrastructure Testing

| Test ID | Scenario | Expected | How to Test |
|---|---|---|---|
| INFRA-01 | Container escape | Isolation holds | `docker exec` from compromised container |
| INFRA-02 | Database access from app | Restricted | Connect to Postgres from non-DB container |
| INFRA-03 | Redis unauthorized access | Auth required | Connect to Redis without password |
| INFRA-04 | MinIO unauthorized access | Auth required | Access MinIO without credentials |
| INFRA-05 | Log injection | Sanitized | Inject newlines/control chars in log fields |
| INFRA-06 | Time-based oracle | No leakage | Measure response time differences for valid/invalid users |

### 2.6 Mobile App Testing

| Test ID | Scenario | Expected | How to Test |
|---|---|---|---|
| MOB-01 | Token storage | Encrypted | Root device, check secure store |
| MOB-02 | API URL manipulation | Validate | Change API URL in app settings |
| MOB-03 | Certificate pinning | Enforced | MITM proxy intercept |
| MOB-04 | Root detection | Detected | Run on rooted device |
| MOB-05 | Deep link abuse | Validated | Craft malicious deep link |
| MOB-06 | Clipboard leakage | Cleared | Copy token, check clipboard |
| MOB-07 | Screenshot prevention | Enabled | Screenshot on sensitive screens |
| MOB-08 | Debug mode detection | Disabled | Attach debugger in production |

---

## 3. Automated Test Scripts

### 3.1 API Security Scanner

```bash
#!/bin/bash
# scripts/pen-test-api.sh — Automated API security checks
# Requires: curl, jq
# Usage: BASE_URL=http://localhost:5001 bash scripts/pen-test-api.sh

set -euo pipefail
BASE_URL="${BASE_URL:-http://localhost:5001}"
API="$BASE_URL/api/v1"
PASS=0
FAIL=0
WARN=0

check() {
  local name="$1" expected="$2" actual="$3"
  if [ "$actual" = "$expected" ]; then
    echo "  ✅ $name"
    PASS=$((PASS + 1))
  else
    echo "  ❌ $name (expected=$expected, got=$actual)"
    FAIL=$((FAIL + 1))
  fi
}

echo "═══════════════════════════════════════════"
echo "  PayGuard API Security Scanner"
echo "  Target: $BASE_URL"
echo "═══════════════════════════════════════════"

# ── 1. Authentication Tests ──────────────────────────
echo -e "\n[1] Authentication"

# AUTH-01: Brute force lockout
echo "  Testing brute force lockout..."
for i in $(seq 1 6); do
  STATUS=$(curl -s -o /dev/null -w '%{http_code}' -X POST "$API/auth/login" \
    -H "Content-Type: application/json" \
    -d '{"login":"test@bruteforce.com","password":"wrong"}')
done
# 6th attempt should be rate-limited or locked
check "Brute force rate limiting" "429" "$STATUS"

# AUTH-02: Invalid JWT
echo "  Testing invalid JWT..."
STATUS=$(curl -s -o /dev/null -w '%{http_code}' "$API/auth/profile" \
  -H "Authorization: Bearer invalid.token.here")
check "Invalid JWT rejected" "401" "$STATUS"

# AUTH-03: Missing JWT on protected endpoint
echo "  Testing missing JWT..."
STATUS=$(curl -s -o /dev/null -w '%{http_code}' "$API/escrow")
check "Missing JWT rejected" "401" "$STATUS"

# AUTH-04: Password policy enforcement
echo "  Testing password policy..."
# The password is not accepted at /auth/register at all any more: registration is NIN-first, and
# the password is set at /auth/setup-credentials (which needs a registration token) or reset at
# /auth/reset-password. Testing it against register only ever proved that unknown fields are
# ignored — the request 400s for the missing NIN and contract version, whatever the password is.
# The DTOs carry the same 12-character rule as IdentityOptions.Password.RequiredLength.
STATUS=$(curl -s -o /dev/null -w '%{http_code}' -X POST "$API/auth/reset-password" \
  -H "Content-Type: application/json" \
  -d '{"email":"weak@test.com","resetCode":"000000","newPassword":"short"}')
check "Weak password rejected (min 12 characters)" "400" "$STATUS"

# ── 2. Authorization Tests ──────────────────────────
echo -e "\n[2] Authorization"

# AUTHZ-01: Admin endpoint without admin token
echo "  Testing admin access control..."
STATUS=$(curl -s -o /dev/null -w '%{http_code}' "$API/admin/users" \
  -H "Authorization: Bearer dummy")
check "Admin endpoint without auth" "401" "$STATUS"

# AUTHZ-02: Kill switch without SuperAdmin
echo "  Testing kill switch access..."
STATUS=$(curl -s -o /dev/null -w '%{http_code}' -X POST "$API/admin/kill-switch" \
  -H "Authorization: Bearer dummy" \
  -H "Content-Type: application/json" \
  -d '{"aspect":"new_escrows","enabled":true}')
check "Kill switch without auth" "401" "$STATUS"

# ── 3. Input Validation Tests ────────────────────────
echo -e "\n[3] Input Validation"

# INJ-01: SQL injection in login
echo "  Testing SQL injection..."
STATUS=$(curl -s -o /dev/null -w '%{http_code}' -X POST "$API/auth/login" \
  -H "Content-Type: application/json" \
  -d '{"login":"admin@test.com'\'' OR 1=1 --","password":"anything"}')
check "SQL injection in login" "400" "$STATUS"

# INJ-02: Markup in a persisted free-text field
echo "  Testing XSS..."
# deviceId is the only free-text string the registration step persists. It used to accept any
# bytes — a "<script>alert(1)</script>" deviceId was stored verbatim (200). It now carries a
# length and charset bound, so the payload is refused at validation.
STATUS=$(curl -s -o /dev/null -w '%{http_code}' -X POST "$API/auth/register" \
  -H "Content-Type: application/json" \
  -d '{"nin":"12345678921","consentToNinVerification":true,"contractVersion":"v1.0","deviceId":"<script>alert(1)</script>"}')
check "XSS in registration" "400" "$STATUS"

# INJ-03: Oversized payload
echo "  Testing oversized payload..."
LARGE_PAYLOAD=$(python3 -c "print('{\"data\":\"' + 'A'*1000000 + '\"}')" 2>/dev/null || echo '{"data":"oversized"}')
STATUS=$(curl -s -o /dev/null -w '%{http_code}' -X POST "$API/auth/login" \
  -H "Content-Type: application/json" \
  -d "$LARGE_PAYLOAD" --max-time 5)
check "Oversized payload handled" "400" "$STATUS" || check "Oversized payload handled" "413" "$STATUS"

# ── 4. Security Headers Tests ────────────────────────
echo -e "\n[4] Security Headers"

HEADERS=$(curl -s -I "$BASE_URL/api/health" 2>/dev/null)

check_header() {
  local name="$1" expected="$2"
  local actual=$(echo "$HEADERS" | grep -i "^$1:" | head -1 | awk '{print $2}' | tr -d '\r')
  if echo "$actual" | grep -qi "$expected"; then
    echo "  ✅ $name: $actual"
    PASS=$((PASS + 1))
  else
    echo "  ❌ $name: missing or wrong (expected: $expected)"
    FAIL=$((FAIL + 1))
  fi
}

check_header "X-Content-Type-Options" "nosniff"
check_header "X-Frame-Options" "DENY"
check_header "X-XSS-Protection" "0"
check_header "Content-Security-Policy" "default-src"
check_header "Referrer-Policy" "strict-origin"
check_header "Permissions-Policy" "camera"

# ── 5. CORS Tests ────────────────────────────────────
echo -e "\n[5] CORS"

# Test with unauthorized origin
CORS_HEADERS=$(curl -s -I -X OPTIONS "$BASE_URL/api/health" \
  -H "Origin: https://evil.com" \
  -H "Access-Control-Request-Method: GET" 2>/dev/null)
CORS_ALLOW=$(echo "$CORS_HEADERS" | grep -i "access-control-allow-origin" | head -1)
if [ -z "$CORS_ALLOW" ] || echo "$CORS_ALLOW" | grep -q "evil.com"; then
  echo "  ❌ CORS allows arbitrary origins"
  FAIL=$((FAIL + 1))
else
  echo "  ✅ CORS blocks unauthorized origins"
  PASS=$((PASS + 1))
fi

# ── Summary ──────────────────────────────────────────
echo -e "\n═══════════════════════════════════════════"
echo "  Results: $PASS passed, $FAIL failed, $WARN warnings"
echo "═══════════════════════════════════════════"

if [ "$FAIL" -gt 0 ]; then
  echo "  ⚠️  Security issues found — review failures above"
  exit 1
else
  echo "  ✅ All security checks passed"
  exit 0
fi
```

### 3.2 Run the Scanner

```bash
# Against local dev
BASE_URL=http://localhost:5001 bash scripts/pen-test-api.sh

# Against staging
BASE_URL=https://staging.api.payguard.com bash scripts/pen-test-api.sh
```

---

## 4. Manual Testing Checklist

### Pre-Test Setup

- [ ] Running backend (docker compose up)
- [ ] Seeded test users (seed-data-mock-comprehensive.sql)
- [ ] Admin JWT token obtained
- [ ] Test buyer/seller JWT tokens obtained
- [ ] Burp Suite / OWASP ZAP configured as proxy

### Authentication

- [ ] Brute force login (verify lockout)
- [ ] JWT forgery (modify payload, resign)
- [ ] JWT expiry (use expired token)
- [ ] Refresh token replay (use same token twice)
- [ ] Session fixation (verify JTI rotation)
- [ ] Password reset flow (full cycle)
- [ ] OTP bypass attempt (submit "1111" in production)
- [ ] Admin bootstrap password (verify forced change)

### Authorization

- [ ] IDOR on transactions (access other user's txn)
- [ ] IDOR on payment links (cancel other user's link)
- [ ] Role escalation (SupportAgent → SuperAdmin)
- [ ] Buyer lock bypass (redeem locked link as wrong buyer)
- [ ] Mock endpoints in production (verify 404)

### Input Validation

- [ ] SQL injection (all text fields)
- [ ] XSS (descriptions, names, error messages)
- [ ] Path traversal (file upload fields)
- [ ] Integer overflow (amount fields)
- [ ] Null byte injection (string fields)
- [ ] SSRF (webhook URLs, callback URLs)

### Business Logic

- [ ] Double-spend (concurrent fund requests)
- [ ] Race condition (concurrent releases)
- [ ] Negative/zero amounts
- [ ] Self-trading (buyer == seller)
- [ ] Fund after cancel
- [ ] Release without delivery
- [ ] Delivery code bypass
- [ ] Reissue limit bypass
- [ ] CBN volume limit bypass

### Infrastructure

- [ ] Container isolation (docker exec from compromised container)
- [ ] Database access restriction
- [ ] Redis authentication
- [ ] MinIO authentication
- [ ] Log injection
- [ ] Time-based oracle

---

## 5. Tools

| Tool | Purpose | Install |
|---|---|---|
| **Burp Suite** | Web app security testing | `https://portswigger.net/burp` |
| **OWASP ZAP** | Automated vulnerability scanning | `https://www.zaproxy.org/` |
| **Nmap** | Network scanning | `apt install nmap` |
| **sqlmap** | SQL injection testing | `apt install sqlmap` |
| **ffuf** | Directory/file fuzzing | `go install github.com/ffuf/ffuf/v2@latest` |
| **jwt_tool** | JWT token testing | `https://github.com/ticarpi/jwt_tool` |
| **Postman** | API testing | `https://www.postman.com/` |
| **MobSF** | Mobile app security analysis | `https://mobsf.github.io/Mobile-Security-Framework-MobSF/` |

---

## 6. Reporting

### Finding Template

```
## Finding: [Title]

**Severity:** Critical / High / Medium / Low / Informational
**CVSS Score:** X.X
**OWASP Category:** A0X:20XX — [Category Name]
**Affected Component:** [Service/Endpoint/File]

### Description
[What is the vulnerability]

### Steps to Reproduce
1. [Step 1]
2. [Step 2]
3. [Step 3]

### Impact
[What an attacker could achieve]

### Remediation
[How to fix]

### References
- [CWE-XXX: Title]
- [OWASP: URL]
```

---

## 7. Schedule

| Phase | Duration | Activities |
|---|---|---|
| **Reconnaissance** | 2 days | Map attack surface, enumerate endpoints, identify technologies |
| **Vulnerability Assessment** | 3 days | Automated scanning, manual testing, business logic review |
| **Exploitation** | 2 days | Attempt to exploit identified vulnerabilities |
| **Post-Exploitation** | 1 day | Assess impact of successful exploits |
| **Reporting** | 2 days | Document findings, create remediation plan |
| **Total** | **10 days** | |
