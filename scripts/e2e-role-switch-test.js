// PayGuard — Active-Role / Token-Refresh E2E Test
// ============================================================================
// Regression test for "Access denied. Required role: Seller" while the user is
// in the Seller view. Covers the FULL server-side contract that both the web
// app and the mobile app rely on:
//
//   1. Login mints a JWT whose role claim is Buyer (roles.FirstOrDefault()).
//      → the web/mobile UI must default to Buyer view at login.//   2. A seller-gated endpoint (POST /payment-links) rejects the Buyer token
//      with 403 "Access denied. Required role: Seller".
//   3. switch-role → Seller re-mints a JWT whose role claim is Seller, and the
//      seller-gated endpoint now succeeds.
//   4. Refresh with the *switch-role* refresh token KEEPS Seller (the backend
//      mints from the session's persisted ActiveRole, not roles.FirstOrDefault).
//      ← the actual bug: the refresh previously demoted Seller back to Buyer.
//   5. Refresh after a plain login KEEPS Buyer (default view is preserved).
//      NOTE: this must run BEFORE switch-role — switching roles revokes the
//      login session (concurrency limit = 1 active session per user), so the
//      login refresh token is dead after the switch.
//
// Run:  node scripts/e2e-role-switch-test.js
//       BASE_URL=http://localhost:5001 node scripts/e2e-role-switch-test.js
// Requires: payguard-web running (docker compose up) with the seeded users
//           from scripts/seed-data-mock-comprehensive.sql present in the DB.
// Exit code 0 if all checks pass, 1 otherwise.
// ============================================================================

const BASE_URL = process.env.BASE_URL || 'http://localhost:5001';
const API = `${BASE_URL}/api/v1`;

// ── Seeded dual-role user (Buyer + Seller, password Test@123) ────────────
// Device-bound account (login requires the registered device id).
const SEEDED_USER = {
  login: process.env.E2E_LOGIN || 'alice@test.com',
  password: process.env.E2E_PASSWORD || 'Test@123',
  deviceId: process.env.E2E_DEVICE_ID || 'dev_ms6lfuo9_fctsvc',
};

let passed = 0;
let failed = 0;

function check(name, condition, detail = '') {
  if (condition) {
    passed += 1;
    console.log(`  ✅ ${name}`);
  } else {
    failed += 1;
    console.log(`  ❌ ${name}${detail ? ` — ${detail}` : ''}`);
  }
}

async function req(method, path, { token, body } = {}) {
  const headers = { 'Content-Type': 'application/json' };
  if (token) headers.Authorization = `Bearer ${token}`;
  const res = await fetch(`${API}${path}`, {
    method,
    headers,
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  const text = await res.text();
  let data = null;
  try {
    data = text ? JSON.parse(text) : null;
  } catch {
    data = text;
  }
  return { status: res.status, ok: res.ok, data, raw: text };
}

// .NET serializes the role claim as ClaimTypes.Role:
// http://schemas.microsoft.com/ws/2008/06/identity/claims/role
const ROLE_CLAIM = 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role';

function jwtRole(accessToken) {
  try {
    const payload = accessToken.split('.')[1];
    const decoded = JSON.parse(
      Buffer.from(payload, 'base64url').toString('utf8'),
    );
    return decoded[ROLE_CLAIM];
  } catch (e) {
    return `decode-error: ${e.message}`;
  }
}

async function main() {
  console.log(`\n▶ Role-switch / refresh regression test — ${BASE_URL}`);
  console.log(`  user: ${SEEDED_USER.login} (Buyer+Seller)`);

  // ── 1. Login → JWT role must be Buyer ─────────────────────────────────
  const login = await req('POST', '/auth/login', {
    body: {
      login: SEEDED_USER.login,
      password: SEEDED_USER.password,
      deviceId: SEEDED_USER.deviceId,
    },
  });
  const loginToken = login.ok ? login.data?.accessToken : null;
  const loginRole = loginToken ? jwtRole(loginToken) : null;
  check('Login succeeds', !!loginToken, login.raw.slice(0, 150));
  check(
    'Login JWT role claim is Buyer (web/mobile must default to Buyer view)',
    loginRole === 'Buyer',
    `got ${loginRole}`,
  );
  check(
    'Login response exposes activeRole = Buyer',
    login.data?.activeRole === 'Buyer',
    `got ${JSON.stringify(login.data?.activeRole)}`,
  );
  if (!loginToken) {
    console.log('\n  Aborting: login failed — cannot continue.');
    process.exit(failed > 0 ? 1 : 0);
  }

  // ── 2. Seller-gated endpoint rejects the Buyer token ─────────────────
  // POST /payment-links is the seller-only create action (RequireRole("Seller")).
  // The body must pass model validation — RequireRole runs AFTER validation as
  // an action filter, so an invalid body yields 400 before the role check.
  // (buyerPublicId is only format-checked at the action layer, so any 9-char
  // value passes model binding; a Seller token then gets 400, never 403.)
  const probeBody = {
    description: 'E2E role-gate probe',
    detailedDescription: 'E2E role-gate probe item for role verification',
    category: 'Electronics',
    quantity: 1,
    unitPrice: 1000,
    buyerPublicId: 'ABCDE1234',
  };
  const gatedAsBuyer = await req('POST', '/payment-links', {
    token: loginToken,
    body: probeBody,
  });
  check(
    'Seller-gated endpoint (POST /payment-links) rejects Buyer token with 403',
    gatedAsBuyer.status === 403 &&
      /required role: seller/i.test(gatedAsBuyer.raw),
    `status ${gatedAsBuyer.status}: ${gatedAsBuyer.raw.slice(0, 120)}`,
  );

  // ── 5a. Plain-login refresh KEEPS Buyer (default-view preservation) ──
  // Runs BEFORE switch-role: the switch revokes the login session (1-active-
  // session concurrency limit), so the login refresh token is dead afterwards.
  const refreshAfterLogin = await req('POST', '/auth/refresh', {
    body: { refreshToken: login.data?.refreshToken },
  });
  const refreshedLoginRole = refreshAfterLogin.ok
    ? jwtRole(refreshAfterLogin.data?.accessToken)
    : null;
  check(
    'Refresh after plain login KEEPS Buyer (default view preserved)',
    refreshedLoginRole === 'Buyer',
    `got ${refreshedLoginRole}`,
  );

  // ── 3. switch-role → Seller re-mints a Seller JWT ────────────────────
  // Uses the LIVE token (the refresh above rotated the session, so the original
  // loginToken's jti is no longer linked — the session's CurrentJti is now the
  // refreshed token's jti and the old jti reverse index was dropped on rotation).
  const refreshedToken = refreshAfterLogin.ok ? refreshAfterLogin.data?.accessToken : loginToken;
  const switched = await req('POST', '/auth/switch-role', {
    token: refreshedToken,
    body: { role: 'Seller' },
  });
  const sellerToken = switched.ok ? switched.data?.accessToken : null;
  const sellerRole = sellerToken ? jwtRole(sellerToken) : null;
  check('switch-role → Seller succeeds', !!sellerToken, switched.raw.slice(0, 150));
  check('Switched JWT role claim is Seller', sellerRole === 'Seller', `got ${sellerRole}`);
  check(
    'Switch response exposes activeRole = Seller',
    switched.data?.activeRole === 'Seller',
    `got ${JSON.stringify(switched.data?.activeRole)}`,
  );
  if (!sellerToken) {
    console.log('\n  Aborting: switch-role failed — cannot continue.');
    process.exit(failed > 0 ? 1 : 0);
  }

  // ── 4. Seller token now passes the seller-gated endpoint ─────────────
  const gatedAsSeller = await req('POST', '/payment-links', {
    token: sellerToken,
    body: probeBody,
  });
  // 400 (buyer-id checksum/KYC) proves the role gate passed; 200 also fine.
  // A 403 or 5xx would mean the gate or backend failed — neither should happen.
  check(
    'Seller-gated endpoint accepts Seller token (400/200, not 403/5xx)',
    gatedAsSeller.status === 400 || gatedAsSeller.status === 200,
    `status ${gatedAsSeller.status}: ${gatedAsSeller.raw.slice(0, 120)}`,
  );

  // ── 5. THE regression: refresh must KEEP Seller ──────────────────────
  // (backend mints from session.ActiveRole, not roles.FirstOrDefault())
  const refreshAfterSwitch = await req('POST', '/auth/refresh', {
    body: { refreshToken: switched.data?.refreshToken },
  });
  const refreshedSellerToken = refreshAfterSwitch.ok
    ? refreshAfterSwitch.data?.accessToken
    : null;
  const refreshedSellerRole = refreshedSellerToken
    ? jwtRole(refreshedSellerToken)
    : null;
  check(
    'Refresh after switch-role succeeds',
    !!refreshedSellerToken,
    refreshAfterSwitch.raw.slice(0, 150),
  );
  check(
    'REGRESSION: refreshed JWT KEEPS Seller (not demoted to Buyer)',
    refreshedSellerRole === 'Seller',
    `got ${refreshedSellerRole}`,
  );
  check(
    'Refresh response exposes activeRole = Seller',
    refreshAfterSwitch.data?.activeRole === 'Seller',
    `got ${JSON.stringify(refreshAfterSwitch.data?.activeRole)}`,
  );



  // ── 7. Same-role sanity: refreshed Seller token still passes gating ──
  if (refreshedSellerToken) {
    const gatedAsRefreshedSeller = await req('POST', '/payment-links', {
      token: refreshedSellerToken,
      body: probeBody,
    });
    check(
      'Refreshed Seller token still passes the seller-gated endpoint',
      gatedAsRefreshedSeller.status === 400 || gatedAsRefreshedSeller.status === 200,
      `status ${gatedAsRefreshedSeller.status}`,
    );
  }

  // ── 8. Tidy: revoke all sessions so the account isn't left in Seller mode ──
  // (logout-all needs an auth'd token; the refreshed Seller token is still valid.)
  if (refreshedSellerToken) {
    const revoke = await req('POST', '/auth/logout-all', {
      token: refreshedSellerToken,
    });
    check('Revokes all sessions on exit (test tidiness)', revoke.ok, revoke.raw.slice(0, 100));
  }

  console.log(`\n  ${passed} passed, ${failed} failed\n`);
  process.exit(failed > 0 ? 1 : 0);
}

main().catch((e) => {
  console.error('  ❌ E2E script error:', e.message);
  process.exit(1);
});
