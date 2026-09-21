// PayGuard — Admin Sessions E2E Test
// ============================================================================
// Verifies the admin Sessions feature (ops visibility into identity.user_sessions
// + surgical force-revoke):
//
//   1. Admin login → GET /api/v1/admin/sessions returns the sessions list with
//      email, activeRole, status, device, and lifecycle timestamps.
//   2. A fresh user login creates an Active session that appears in the list.
//   3. Admin force-revokes exactly that session (not all of the user's sessions).
//   4. The revoked user's token is dead on its next request (per-request session
//      check rejects it) — this is the logout-on-next-request contract.
//   5. Re-revoking the same session is rejected (400, already revoked).
//   6. The user can log in again — revoke is surgical, not a ban.
//   7. decodeJwtRole (the web reload role source of truth, mirrored here) reads
//      the active_role claim from a fresh login token.
//
// Run:  node scripts/e2e-sessions-test.js
//       WEB_URL=http://localhost:5001 ADMIN_URL=http://localhost:5002 node scripts/e2e-sessions-test.js
//       ADMIN_PASSWORD=<admin password> node scripts/e2e-sessions-test.js
// ADMIN_PASSWORD: the CURRENT admin password. A freshly seeded admin's bootstrap
// password is the random one logged once at AdminApi startup; the first run of this
// script rotates it via the real change-password flow, so subsequent runs must pass
// the ROTATED password (the script rotates to 'PayGuard_Admin_2026!' by default).
// Requires: payguard-web + payguard-admin-api running with mock providers (the docker
//           compose stack), so the OTP code `111111` is accepted. The user under test is
//           provisioned by this script through the real registration flow and deleted
//           again at the end; no seeded accounts are needed. Set E2E_LOGIN when you want
//           it to use an existing account instead (rate limits: Auth 10/min,
//           AuthRegister 3/min — a cold provision can wait out a window).
// Exit code 0 if all checks pass, 1 otherwise.
// ============================================================================

import { deleteUsers, installExitCleanup, provisionOrLogin } from './lib/e2e-provision.js';

const WEB = process.env.WEB_URL || 'http://localhost:5001';
const ADMIN = process.env.ADMIN_URL || 'http://localhost:5002';
const WEB_API = `${WEB}/api/v1`;
const ADMIN_API = `${ADMIN}/api/v1/admin`;

const ADMIN_USER = {
  login: process.env.ADMIN_LOGIN || 'admin@payguard.com',
  // Bootstrap admin password (set via Admin:BootstrapPassword in .env, or the
  // random one logged once at AdminApi startup).
  password: process.env.ADMIN_PASSWORD || '',
};
const E2E_ACCOUNT = {
  envLogin: process.env.E2E_LOGIN,
  envPassword: process.env.E2E_PASSWORD,
  envDeviceId: process.env.E2E_DEVICE_ID,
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

async function postJson(url, body, token) {
  const res = await fetch(url, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
    body: JSON.stringify(body),
  });
  let data = null;
  try { data = await res.json(); } catch { /* non-JSON body */ }
  return { status: res.status, data };
}

/**
 * The Auth limiter (10/min) is shared with provisioning, so the logins this suite makes
 * right after provisioning can be rejected with 429. Wait the window out — a
 * rate-limited run must not be reported as a product failure.
 */
async function authPost(url, body, token) {
  let res = await postJson(url, body, token);
  let attempt = 0;
  while (res.status === 429 && attempt < 4) {
    attempt += 1;
    console.log(`  ⏳ ${url}: rate limited (429), waiting 65s [${attempt}/4]`);
    await new Promise((resolve) => setTimeout(resolve, 65_000));
    res = await postJson(url, body, token);
  }
  return res;
}

async function getJson(url, token) {
  const res = await fetch(url, { headers: { Authorization: `Bearer ${token}` } });
  let data = null;
  try { data = await res.json(); } catch { /* non-JSON body */ }
  return { status: res.status, data };
}

// Mirrors the decodeJwtRole helper added to wwwroot/app/app.js — duplicated here so
// the exact claim-reading logic is verified against a live token.
function decodeJwtRole(token) {
  try {
    if (!token) return null;
    const part = token.split('.')[1];
    if (!part) return null;
    const b64 = part.replace(/-/g, '+').replace(/_/g, '/');
    const json = JSON.parse(Buffer.from(b64.padEnd(b64.length + (4 - (b64.length % 4)) % 4, '='), 'base64').toString('utf8'));
    return json['active_role'] || json['role'] ||
      json['http://schemas.microsoft.com/ws/2008/06/identity/claims/role'] || null;
  } catch { return null; }
}

async function main() {
  console.log('Admin Sessions E2E\n');

  // ── 1. Admin login ────────────────────────────────────────────────────
  if (!ADMIN_USER.password) {
    console.error('  ❌ Set ADMIN_PASSWORD (bootstrap admin password from the AdminApi startup log)');
    process.exit(1);
  }

  // Freshly seeded admins have MustChangePassword set — rotate the bootstrap
  // password through the real change-password flow before the API unblocks.
  const ROTATED_PASSWORD = process.env.ADMIN_ROTATED_PASSWORD || 'PayGuard_Admin_2026!';
  let adminPassword = ADMIN_USER.password;

  let adminLogin = await postJson(`${ADMIN}/api/v1/admin/auth/login`,
    { login: ADMIN_USER.login, password: adminPassword });
  check('Admin login', adminLogin.status === 200, `status ${adminLogin.status}`);
  if (adminLogin.status !== 200) process.exit(1);

  let adminToken = adminLogin.data.accessToken;
  if (adminLogin.data.mustChangePassword) {
    const rotated = await postJson(`${ADMIN}/api/v1/admin/auth/change-password`,
      { currentPassword: adminPassword, newPassword: ROTATED_PASSWORD }, adminToken);
    check('Admin rotates the bootstrap password', rotated.status === 200, `status ${rotated.status}`);
    if (rotated.status !== 200) process.exit(1);
    adminPassword = ROTATED_PASSWORD;
    adminLogin = await postJson(`${ADMIN}/api/v1/admin/auth/login`,
      { login: ADMIN_USER.login, password: adminPassword });
    check('Re-login with rotated password', adminLogin.status === 200, `status ${adminLogin.status}`);
    if (adminLogin.status !== 200) process.exit(1);
    adminToken = adminLogin.data.accessToken;
  }

  // ── 2. Sessions list shape ────────────────────────────────────────────
  const list = await getJson(`${ADMIN_API}/sessions?page=1&pageSize=20`, adminToken);
  check('GET /sessions returns 200', list.status === 200, `status ${list.status}`);
  const items = list.data?.items || [];
  check('Sessions list has rows', items.length > 0);
  if (items.length > 0) {
    const first = items[0];
    // Sessions are created for app users (Buyer/Seller) AND admin accounts
    // (SuperAdmin/Admin/etc. — admin logins go through the same session table).
    check('Row carries email + activeRole + status + device',
      typeof first.email === 'string' &&
      typeof first.activeRole === 'string' && first.activeRole.length > 0 &&
      typeof first.status === 'string' &&
      typeof first.createdAt === 'string',
      JSON.stringify({ email: first.email, role: first.activeRole, status: first.status }));
  }

  // The admin token is already in hand; hand it to the exit hook so an aborting check
  // still removes the account this run creates.
  installExitCleanup({ adminUrl: ADMIN, adminToken });

  // ── 3. Provision the user under test (registration flow + KYC) ────────
  const account = await provisionOrLogin(1, {
    baseUrl: WEB,
    envLogin: E2E_ACCOUNT.envLogin,
    envPassword: E2E_ACCOUNT.envPassword,
    envDeviceId: E2E_ACCOUNT.envDeviceId,
    prefix: 'e2e-sessions',
  });
  console.log(`  · account: ${account.login} (${account.provisioned ? 'provisioned' : 'existing'})`);

  // ── 3b. Create a fresh session via a real user login ──────────────────
  const userLogin = await authPost(`${WEB_API}/auth/login`,
    { login: account.login, password: account.password, deviceId: account.deviceId });
  check('User login succeeds (creates an Active session)', userLogin.status === 200, `status ${userLogin.status}`);
  if (userLogin.status !== 200) process.exit(1);
  const userToken = userLogin.data.accessToken;
  const userId = userLogin.data.userId;

  // ── 4. Find that session in the admin list (email search) ─────────────
  const search = await getJson(
    `${ADMIN_API}/sessions?search=${encodeURIComponent(account.login)}`, adminToken);
  const activeSessions = (search.data?.items || [])
    .filter(s => s.userId === userId && s.status === 'Active');
  check('Admin finds the user\'s active session by email search', activeSessions.length >= 1,
    `${activeSessions.length} active session(s) found`);
  if (activeSessions.length < 1) process.exit(1);
  const target = activeSessions[0];

  // ── 5. Revoke exactly that session ────────────────────────────────────
  const revoke = await postJson(`${ADMIN_API}/sessions/${target.id}/revoke`,
    { reason: 'E2E: force-revoke verification' }, adminToken);
  check('Admin force-revokes the session (200)', revoke.status === 200, `status ${revoke.status}`);

  // ── 6. Revoked user's token is dead on its next request ───────────────
  const profile = await getJson(`${WEB_API}/auth/profile`, userToken);
  check('Revoked token rejected on next request (401)',
    profile.status === 401 || profile.status === 403, `status ${profile.status}`);

  // ── 7. Re-revoking an already-revoked session is rejected ─────────────
  const reRevoke = await postJson(`${ADMIN_API}/sessions/${target.id}/revoke`,
    { reason: 'again' }, adminToken);
  check('Revoking an already-revoked session is rejected (400)',
    reRevoke.status === 400, `status ${reRevoke.status}`);

  // ── 8. User can log in again — revoke is surgical, not a ban ──────────
  const reLogin = await authPost(`${WEB_API}/auth/login`,
    { login: account.login, password: account.password, deviceId: account.deviceId });
  check('User can log in again after revoke', reLogin.status === 200, `status ${reLogin.status}`);

  // ── 9. decodeJwtRole on a live token ──────────────────────────────────
  const token = reLogin.data?.accessToken;
  if (token) {
    const role = decodeJwtRole(token);
    check('decodeJwtRole reads the active_role claim (fresh login → Buyer)',
      role === 'Buyer', `got ${role}`);
  } else {
    check('decodeJwtRole reads the active_role claim (fresh login → Buyer)', false, 'no token');
  }

  // ── 10. Cleanup: delete only what this run provisioned ────────────────
  if (account.provisioned && process.env.E2E_KEEP_USERS !== '1') {
    try {
      await deleteUsers({
        adminUrl: ADMIN,
        adminToken,
        users: [account],
        reason: 'e2e-sessions-test cleanup',
      });
    } catch (error) {
      console.log(`  ⚠️  cleanup skipped: ${error.message}`);
    }
  }

  console.log(`\n${passed} passed, ${failed} failed`);
  process.exit(failed === 0 ? 0 : 1);
}

main().catch(err => { console.error(err); process.exit(1); });
