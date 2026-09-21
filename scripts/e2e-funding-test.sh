#!/usr/bin/env bash
# PayGuard — End-to-End Funding Test
# Tests: user registration → KYC → escrow creation → funding
#
# ---------------------------------------------------------------------------
# SUPERSEDED — this now delegates to scripts/e2e-payment-link-flow-test.js.
#
# The original script had drifted so far it could not run at all, and it never
# asserted anything (it printed ✅/❌ and always exited 0):
#   · BASE pointed at http://localhost:5105, not the web host's 5001
#   · OTPs were the 4-digit "1111"; VerifyEmailRequest requires exactly 6 digits
#   · the NINs, emails and phone numbers were literals, so the second run collided
#     with the first run's accounts
#   · POST /kyc/documents and POST /transactions/{id}/fund no longer exist
#     (KYC is /kyc/verify-bvn + /kyc/bank-account; escrow funding is
#      POST /escrow/{id}/fund, and /api/v1/transactions is /api/v1/escrow)
#   · POST /escrow used a buyerId/amount/timelineDays payload the DTO rejects
#
# The maintained suite covers the same ground and asserts it properly: it
# provisions its own KYC-verified buyer and seller (minting their escrow
# identities), the seller creates a payment link, the buyer redeems it and pays
# through the mock provider, and Funding is verified from BOTH parties'
# transaction views plus the timeline — then the accounts are deleted again.
# That is the funding path, asserted, with cleanup.
#
# Kept as a wrapper so the existing invocation and any notes that reference it
# keep working. Run the maintained suite directly for the full report:
#   node scripts/e2e-payment-link-flow-test.js
# ---------------------------------------------------------------------------
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

echo "============================================"
echo "  PayGuard E2E Funding Test"
echo "  (delegating to e2e-payment-link-flow-test.js — see the header)"
echo "============================================"
echo ""

# BASE_URL is honoured by the maintained suite, so a non-default host keeps working.
if [ -n "${1:-}" ]; then
    export BASE_URL="$1"
fi

exec node "$SCRIPT_DIR/e2e-payment-link-flow-test.js"
