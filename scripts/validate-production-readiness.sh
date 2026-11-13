#!/bin/sh
# validate-production-readiness.sh
# Validates the docs/security/SECURITY_AUDIT.md Production Cutover Checklist prerequisites
# before routing real traffic to a production deployment. Fail-closed: any
# failing check exits non-zero with a clear remediation hint.
#
# Usage:
#   ./scripts/validate-production-readiness.sh            # from repo root
#   ENV_FILE=/path/to/prod.env ./scripts/validate-production-readiness.sh
#
# Exit codes:
#   0 - all checks passed
#   1 - one or more hard failures (do NOT deploy)
#   2 - warnings only (deployable, but review them)

set -u

REPO_ROOT=$(cd "$(dirname "$0")/.." && pwd)
ENV_FILE="${ENV_FILE:-$REPO_ROOT/.env}"
PASS=0
FAIL=0
WARN=0

say()   { printf '%s\n' "$*"; }
pass()  { PASS=$((PASS+1)); say "  ✅ $*"; }
fail()  { FAIL=$((FAIL+1)); say "  ❌ $*"; }
warn()  { WARN=$((WARN+1)); say "  ⚠️  $*"; }

env_val() {
    # Read a KEY=value pair from the env file (no expansion, no comments).
    # Strips only the leading "KEY=" prefix so values containing '=' (e.g.
    # base64 JWT secrets with '==' padding) survive intact; also strips
    # surrounding double quotes that .env files commonly use.
    [ -f "$ENV_FILE" ] || return 1
    sed -n "s/^$1=//p" "$ENV_FILE" \
        | head -n 1 \
        | sed -e 's/^[" ]*//' -e 's/[" \r]*$//'
}

say ""
say "PayGuard production-readiness validation"
say "  Env file : ${ENV_FILE:-<unset — checking process env only>}"
say ""

# ── 1. CORS: never '*'; explicit origins pinned ────────────────────────────
say "1) CORS configuration"
cors=$(env_val "Cors__AllowedOrigins__0"; env_val "Cors:AllowedOrigins:0")
if printf '%s' "$cors" | grep -q '\*'; then
    fail "CORS is set to '*' — the app refuses to boot in Production, and this is the #1 misconfiguration. Pin explicit origins."
elif [ -z "$cors" ]; then
    warn "Cors__AllowedOrigins not found in env — app denies all cross-origin in Production (fail-closed), verify that is intended."
else
    pass "CORS pinned to explicit origin(s): $cors"
fi

# ── 2. Mock endpoints must be OFF ───────────────────────────────────────────
say "2) Mock endpoints"
mock=$(env_val "Mock__Enabled"; env_val "Mock:Enabled")
case "$mock" in
    ""|"false"|"False"|"0") pass "Mock__Enabled is off (mock routes return 404)";;
    *) fail "Mock__Enabled=$mock — mock controllers would be mounted in Production. Set it to false.";;
esac

# ── 3. OTP mock validation must be OFF ──────────────────────────────────────
say "3) OTP mock validation"
otp=$(env_val "Otp__AllowMockValidation"; env_val "Otp:AllowMockValidation")
case "$otp" in
    ""|"false"|"False"|"0") pass "Otp__AllowMockValidation is off (universal '1111' code disabled)";;
    *) fail "Otp__AllowMockValidation=$otp — the universal OTP bypass is enabled. Set it to false.";;
esac

# ── 4. JWT secret: set + >= 32 chars ────────────────────────────────────────
say "4) JWT secret"
jwt=$(env_val "Jwt__Secret"; env_val "Jwt:Secret")
if [ -z "$jwt" ]; then
    fail "Jwt__Secret is not set — JWT validation cannot work."
elif [ "${#jwt}" -lt 32 ]; then
    fail "Jwt__Secret is only ${#jwt} chars — must be >= 32 chars. Rotate with scripts/rotate-credentials.sh --yes."
else
    pass "Jwt__Secret set (${#jwt} chars, >= 32)."
fi

# ── 4b. NIN HMAC secret: set + >= 32 chars ──────────────────────────────────
say "4b) NIN HMAC secret"
nin_hmac=$(env_val "NIN_HMAC_SECRET")
if [ -z "$nin_hmac" ]; then
    fail "NIN_HMAC_SECRET is not set - NIN registration and duplicate checks cannot work."
elif [ "${#nin_hmac}" -lt 32 ]; then
    fail "NIN_HMAC_SECRET is only ${#nin_hmac} chars - must be >= 32 chars."
else
    pass "NIN_HMAC_SECRET set (${#nin_hmac} chars, >= 32)."
fi

# ── 5. Admin bootstrap password: set, not the known default ─────────────────
say "5) Admin bootstrap"
bootstrap=$(env_val "Admin__BootstrapPassword"; env_val "Admin:BootstrapPassword")
if [ -z "$bootstrap" ]; then
    fail "Admin__BootstrapPassword is not set — Production refuses to seed with a generated password."
elif printf '%s' "$bootstrap" | grep -q 'Admin@123'; then
    fail "Admin__BootstrapPassword equals the known default — rotate immediately."
else
    pass "Admin__BootstrapPassword set (not the default)."
fi

# ── 6. Secrets / connection strings present ─────────────────────────────────
say "6) Secrets & connection strings"
missing_secrets=""
for key in "Paystack__SecretKey" "AuditExport__SigningKey" "PaymentLink__SigningKey" "ConnectionStrings__DefaultConnection"; do
    v=$(env_val "$key")
    [ -z "$v" ] && missing_secrets="$missing_secrets $key"
done
if [ -n "$missing_secrets" ]; then
    fail "Missing secrets:$missing_secrets"
else
    pass "All required secrets present."
fi

# ── 7. Environment guard: must NOT be Development ───────────────────────────
say "7) Environment"
aspnetcore_env=$(env_val "ASPNETCORE_ENVIRONMENT"; printf '%s' "${ASPNETCORE_ENVIRONMENT:-}")
case "$aspnetcore_env" in
    "Production") pass "ASPNETCORE_ENVIRONMENT=Production";;
    ""|*) warn "ASPNETCORE_ENVIRONMENT=${aspnetcore_env:-<unset>} — expected 'Production' for cutover.";;
esac

# ── 8. MustChangePassword rotation for pre-existing admins ──────────────────
say "8) Admin password rotation"
say "    Ops action: run  scripts/revoke-all-sessions.sh --yes --force-rotation  before cutover."
say "    (Revokes DB+Redis sessions AND forces MustChangePassword on all Backend admins.)"

# ── Summary ─────────────────────────────────────────────────────────────────
say ""
say "────────────────────────────────────────────"
say "Result: $PASS passed, $FAIL failed, $WARN warned"
say "────────────────────────────────────────────"
if [ "$FAIL" -gt 0 ]; then
    say "❌ NOT READY — fix the failures above before deploying."
    exit 1
elif [ "$WARN" -gt 0 ]; then
    say "⚠️  READY with warnings — review them, then deploy."
    exit 2
else
    say "✅ READY — all production-readiness checks passed."
    exit 0
fi
