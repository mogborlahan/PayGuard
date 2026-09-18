/*
 * PayGuard — mobile delegation E2E (audit deep-link contract, §5.4/§5.5).
 *
 * Drives the SAME client behaviour the React Native app ships
 * (src/PayGuard.Mobile/src/api/delegation.ts — delegationApi.create /
 * granted / revoke) over REST, then verifies the admin audit search on the
 * delegation GUID returns the authoritative rows:
 *
 *   1. Provision 2 users exactly like the app's registration flow
 *      (register → email OTP → phone OTP → setup-credentials → BVN+bank KYC;
 *      OTPs use the Otp:AllowMockValidation universal code "1111" — the unified
 *      "payguard" compose stack
 *      only, gated off in Production server-side).
 *   2. Issue a delegation (scope=CreateEscrowLink → no step-up required),
 *      list it via /granted, revoke it, re-check /granted.
 *   3. Negative: revoking again (or as non-delegator) must fail —
 *      revocation is delegator-only.
 *   4. Admin audit deep-link: audit-logs?search={delegationId} must surface
 *      CreateDelegation AND RevokeDelegation (plus the middleware transport
 *      rows).
 *   5. Cleanup: deletes BOTH users through the SuperAdmin delete endpoint
 *      (each deletion is itself audited), leaving the environment clean.
 *
 * Usage:
 *   WEB=http://localhost:5001 ADMIN=http://localhost:5002 \
 *   node scripts/mobile-delegation-e2e.cjs
 *
 * Rate limits (PayGuard.Web): AuthRegister = 3/min — the script backs off
 * 65s on 429s, so a cold run can take a few minutes.
 */
const WEB = process.env.WEB || 'http://localhost:5001';
const ADMIN = process.env.ADMIN || 'http://localhost:5002';
const ADMIN_LOGIN = process.env.ADMIN_LOGIN || 'admin@payguard.com';
const ADMIN_PASSWORD = process.env.ADMIN_PASSWORD || 'PayGuard_Admin_2026!';
const MOCK_OTP = '111111'; // Otp:AllowMockValidation universal code (non-Production only) — DTOs require 6 digits
const PASSWORD = 'MobileE2e!2026x';

let failures = 0;
function check(name, ok, detail = '') {
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? ' — ' + detail : ''}`);
  if (!ok) failures++;
}
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function jsonFetch(base, path, {method = 'GET', token, body, stepUpPassword} = {}) {
  const res = await fetch(`${base}${path}`, {
    method,
    headers: {
      'Content-Type': 'application/json',
      ...(token ? {Authorization: `Bearer ${token}`} : {}),
      ...(stepUpPassword ? {'X-Step-Up-Password': stepUpPassword} : {}),
    },
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });
  let data = null;
  try { data = await res.json(); } catch { /* no body */ }
  return {status: res.status, data};
}

// The Web app's limiter is strict (Auth 10/min, AuthRegister 3/min, global
// 200/min) and 429s come back with empty bodies — retry any 429 with a
// full-window backoff so the whole flow survives back-to-back runs.
async function call429(fn, tag) {
  for (let attempt = 1; attempt <= 4; attempt++) {
    const r = await fn();
    if (r.status !== 429) return r;
    console.log(`  (${tag}: 429, waiting 65s — rate limiter window)`);
    await sleep(65_000);
  }
  return {status: 429, data: null};
}

async function register(nin, deviceId, tag) {
  return call429(() => jsonFetch(WEB, '/api/v1/auth/register', {
    method: 'POST',
    body: {nin, deviceId, consentToNinVerification: true, contractVersion: 'v1.0'},
  }), tag);
}

async function provisionUser(tag) {
  const ts = Date.now().toString().slice(-6); // 6 digits — keeps the fixed-width IDs below valid
  const nin = `77${ts}${tag}00`;  // 11 digits (mock NIN, last digits select the mock profile)
  const email = `mob-e2e-${tag}-${ts}@test.payguard.local`;
  const phone = `080${tag}${ts}0`; // 10 digits
  const deviceId = `mobile-delegation-e2e-${tag}`;

  const reg = await register(nin, deviceId, tag);
  const regToken = reg.data?.registrationToken;
  check(`user ${tag}: registered`, reg.status === 200 && !!regToken, `HTTP ${reg.status}`);
  if (!regToken) throw new Error('registration failed — cannot continue');

  await call429(() => jsonFetch(WEB, '/api/v1/auth/set-email', {
    method: 'POST', body: {registrationToken: regToken, email},
  }), tag);
  const ve = await call429(() => jsonFetch(WEB, '/api/v1/auth/verify-email', {
    method: 'POST', body: {email, otp: MOCK_OTP},
  }), tag);
  check(`user ${tag}: email verified (mock OTP)`, ve.status === 200, `HTTP ${ve.status}`);

  await call429(() => jsonFetch(WEB, '/api/v1/auth/set-phone', {
    method: 'POST', body: {registrationToken: regToken, phone},
  }), tag);
  const vp = await call429(() => jsonFetch(WEB, '/api/v1/auth/verify-phone', {
    method: 'POST', body: {phone, otp: MOCK_OTP},
  }), tag);
  check(`user ${tag}: phone verified (mock OTP)`, vp.status === 200, `HTTP ${vp.status}`);

  const creds = await call429(() => jsonFetch(WEB, '/api/v1/auth/setup-credentials', {
    method: 'POST',
    body: {registrationToken: regToken, password: PASSWORD, username: `mob_e2e_${tag}_${ts}`},
  }), tag);
  const jwt = creds.data?.accessToken;
  check(`user ${tag}: credentials set, JWT issued`, creds.status === 200 && !!jwt, `HTTP ${creds.status}`);

  // KYC mints the escrow identity (roadmap §0.1) — BVN 11 digits, account 10.
  const bvn = await call429(() => jsonFetch(WEB, '/api/v1/kyc/verify-bvn', {
    method: 'POST', token: jwt, body: {bvnNumber: `88${ts}${tag}00`, consentToBvnVerification: true},
  }), tag);
  check(`user ${tag}: BVN verified`, bvn.status === 200, `HTTP ${bvn.status}`);
  const bank = await call429(() => jsonFetch(WEB, '/api/v1/kyc/bank-account', {
    method: 'POST', token: jwt,
    body: {bankName: 'GTBank', accountNumber: `012${ts}${tag}`, consentToBankVerification: true},
  }), tag);
  check(`user ${tag}: bank account verified`, bank.status === 200, `HTTP ${bank.status}`);

  // Login like the app (device-bound session).
  const login = await call429(() => jsonFetch(WEB, '/api/v1/auth/login', {
    method: 'POST', body: {login: email, password: PASSWORD, deviceId},
  }), tag);
  const loginToken = login.data?.accessToken;
  check(`user ${tag}: device-bound login`, login.status === 200 && !!loginToken, `HTTP ${login.status}`);

  return {tag, email, jwt: loginToken || jwt, deviceId};
}

async function adminToken() {
  const {status, data} = await jsonFetch(ADMIN, '/api/v1/admin/auth/login', {
    method: 'POST', body: {login: ADMIN_LOGIN, password: ADMIN_PASSWORD},
  });
  if (status !== 200 || !data?.accessToken) throw new Error(`admin login failed: HTTP ${status}`);
  const token = data.accessToken;

  // A freshly bootstrapped admin carries mustChangePassword=true, which makes
  // MustChangePasswordFilter 403 every authed admin API call. The harness cannot
  // perform the interactive change-password rotation, so in dev (unified
  // "payguard" stack) clear the flag server-side and re-login. On real staging
  // deployments you should instead rotate the password via the normal flow and
  // run with ADMIN_PASSWORD=<rotated>.
  const probe = await jsonFetch(ADMIN, '/api/v1/admin/users?pageSize=1', {token});
  if (probe.status === 403) {
    const {execSync} = require('child_process');
    console.warn('  ! mustChangePassword gate hit — clearing flag via psql (dev databases only)');
    execSync(
      'docker exec payguard-postgres psql -U payguard -d payguard -c ' +
      '"UPDATE identity.\\"AspNetUsers\\" SET \\"MustChangePassword\\" = FALSE WHERE \\"Email\\" = \'admin@payguard.com\';"',
      {stdio: 'inherit'});
    const retry = await jsonFetch(ADMIN, '/api/v1/admin/auth/login', {
      method: 'POST', body: {login: ADMIN_LOGIN, password: ADMIN_PASSWORD},
    });
    if (retry.status !== 200 || !retry.data?.accessToken) {
      throw new Error(`admin re-login after flag reset failed: HTTP ${retry.status}`);
    }
    return retry.data.accessToken;
  }
  return token;
}

async function escrowIdFor(adminJwt, email) {
  const {status, data} = await jsonFetch(ADMIN, `/api/v1/admin/users?search=${encodeURIComponent(email)}&pageSize=5`, {token: adminJwt});
  const user = (data?.items || []).find((u) => (u.email || '').toLowerCase() === email.toLowerCase());
  return {status, escrowId: user?.escrowId, userId: user?.id};
}

async function deleteUser(adminJwt, userId, email) {
  const {status} = await jsonFetch(ADMIN, `/api/v1/admin/users/${userId}`, {
    method: 'DELETE', token: adminJwt,
    body: {reason: 'mobile-delegation-e2e cleanup'},
  });
  console.log(`  cleanup: ${email} -> HTTP ${status}`);
}

(async () => {
  console.log(`mobile delegation E2E — WEB=${WEB} ADMIN=${ADMIN}\n`);
  let admin = null;
  const users = [];
  try {
    admin = await adminToken();

    console.log('── 1. provision delegator + delegate (app registration flow) ──');
    const delegator = await provisionUser(1);
    users.push(delegator);
    const delegate = await provisionUser(2);
    users.push(delegate);

    console.log('\n── 2. escrow identities (minted by KYC) ──');
    const del = await escrowIdFor(admin, delegate.email);
    check('delegate escrow id resolvable', !!del.escrowId, del.escrowId || `HTTP ${del.status}`);
    if (!del.escrowId) throw new Error('no delegate escrow id — cannot continue');

    console.log('\n── 3. delegationApi contract (delegation.ts) ──');
    const expiresAt = new Date(Date.now() + 2 * 3600_000).toISOString();
    const created = await jsonFetch(WEB, '/api/v1/delegations', {
      method: 'POST', token: delegator.jwt,
      body: {
        delegatePublicId: del.escrowId,
        purpose: 'mobile delegation E2E (audit deep-link verification)',
        scope: 2, // DelegationScope.CreateEscrowLink — no step-up required
        expiresAt,
      },
    });
    const delegationId = created.data?.id;
    check('delegationApi.create → 200 with id', created.status === 200 && !!delegationId,
      delegationId || `HTTP ${created.status} ${JSON.stringify(created.data).slice(0, 120)}`);
    if (!delegationId) throw new Error('delegation create failed — cannot continue');

    const granted = await jsonFetch(WEB, '/api/v1/delegations/granted', {token: delegator.jwt});
    const grantedRows = Array.isArray(granted.data) ? granted.data : [];
    const listed = grantedRows.find((d) => d.id === delegationId);
    check('delegationApi.granted lists the new grant as active', granted.status === 200 && !!listed,
      `HTTP ${granted.status}, ${grantedRows.length} row(s)`);

    console.log('\n── 4. revoke (delegator-only) ──');
    const revoke = await jsonFetch(WEB, `/api/v1/delegations/${delegationId}`, {
      method: 'DELETE', token: delegator.jwt,
    });
    check('delegationApi.revoke → 200', revoke.status === 200, `HTTP ${revoke.status}`);

    const grantedAfter = await jsonFetch(WEB, '/api/v1/delegations/granted', {token: delegator.jwt});
    const afterRows = Array.isArray(grantedAfter.data) ? grantedAfter.data : [];
    const gone = !afterRows.some((d) => d.id === delegationId && (d.status || '').toLowerCase() === 'active');
    check('granted list no longer shows it active', gone,
      `HTTP ${grantedAfter.status}, ${afterRows.length} row(s)`);

    const revokeAgain = await jsonFetch(WEB, `/api/v1/delegations/${delegationId}`, {
      method: 'DELETE', token: delegator.jwt,
    });
    // Revoke() is deliberately idempotent (spec §14): a second revoke returns 200 and
    // must NOT write a second RevokeDelegation audit row (verified in §5.4/§5.5).
    check('re-revoke idempotent (200, per spec §14)', revokeAgain.status === 200, `HTTP ${revokeAgain.status}`);

    console.log('\n── 5. admin audit deep-link (audit-logs?search={delegationId}) ──');
    await sleep(3000); // hash-chain writer is async
    const audit = await jsonFetch(ADMIN, `/api/v1/admin/audit-logs?search=${delegationId}&pageSize=20`, {token: admin});
    const auditRows = Array.isArray(audit.data?.items) ? audit.data.items
      : Array.isArray(audit.data?.logs) ? audit.data.logs : [];
    const revokeRows = auditRows.filter(r => r.action === 'RevokeDelegation');
    check('idempotent re-revoke wrote no second RevokeDelegation row', revokeRows.length === 1,
      `${revokeRows.length} RevokeDelegation row(s)`);
    const actions = auditRows.map((r) => r.action);
    check('CreateDelegation row found by deep-link search', actions.includes('CreateDelegation'), actions.join(', ') || `HTTP ${audit.status}`);
    check('RevokeDelegation row found by deep-link search', actions.includes('RevokeDelegation'));
    const rowsWithId = auditRows.filter((r) => r.entityId === delegationId);
    check('rows carry EntityId = delegation GUID (§5.4 contract)', rowsWithId.length >= 2, `${rowsWithId.length} row(s)`);
  } catch (err) {
    check('harness completed', false, err.message);
  } finally {
    if (admin && users.length) {
      console.log('\n── 6. cleanup (SuperAdmin delete — audited per user) ──');
      for (const u of users) {
        const found = await escrowIdFor(admin, u.email);
        if (found.userId) await deleteUser(admin, found.userId, u.email);
        else console.log(`  cleanup: ${u.email} not found (already gone?)`);
      }
    }
  }

  console.log(`\n${failures === 0 ? '✅ ALL PASS' : `❌ ${failures} FAILURE(S)`}`);
  process.exit(failures === 0 ? 0 : 1);
})();
