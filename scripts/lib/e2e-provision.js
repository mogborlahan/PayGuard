/*
 * Shared E2E provisioning — the registration flow the mobile app ships, over REST.
 *
 *   register → email OTP → phone OTP → setup-credentials → BVN + bank KYC → login
 *
 * Why this exists: the API-based E2E scripts used to log in as demo users
 * (alice@test.com / Test@123) that nothing actually created. seed-data-mock-comprehensive.sql
 * reads like a seed but only inserts `mock.*` config rows — its user table is a comment — so
 * every one of those suites failed at its first login on a database built from the migrations.
 * scripts/mobile-delegation-e2e.cjs is the only harness that provisioned its own users, which
 * is why it was the only one that passed.
 *
 * Provisioning through the API rather than by SQL is deliberate: it exercises the real
 * contract (NIN + consent + contract version, the 12-character password policy, OTP
 * verification, the KYC steps that mint the escrow identity) and stays correct when the
 * schema moves.
 *
 * OTPs are the mock validation code `111111`, accepted only when Otp:AllowMockValidation is
 * enabled (non-Production, i.e. the unified `payguard` compose stack and CI).
 */

import { execSync } from 'node:child_process';

export const MOCK_OTP = '111111';
// Identity enforces Password.RequiredLength = 12; 12+ chars or provisioning 400s.
export const DEFAULT_PASSWORD = 'PayGuard_E2E_2026!';
export const CONTRACT_VERSION = 'v1.0';

export const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

/** One HTTP call, parsed. `ok` mirrors fetch's res.ok; `raw` is the body text for failure detail. */
export async function api(baseUrl, path, { method = 'GET', token, body } = {}) {
  const res = await fetch(`${baseUrl}${path}`, {
    method,
    headers: {
      'Content-Type': 'application/json',
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  const raw = await res.text();
  let data = null;
  try { data = raw ? JSON.parse(raw) : null; } catch { data = raw; }
  return { ok: res.ok, status: res.status, data, raw };
}

/**
 * PayGuard.Web rate-limits the auth surface per client: Auth 10/min (shared by every
 * set-… and verify-… step), AuthRegister 3/min, AuthLogin 5/min — all sliding windows with
 * QueueLimit 0, so a burst is rejected outright rather than queued. Provisioning three
 * accounts issues ~21 auth calls, which cannot fit in one window, so each call waits the
 * window out instead of failing the suite. A cold run therefore takes a few minutes;
 * that is the limiter working, not the harness stalling.
 */
export async function withAuthBackoff(fn, tag = '', maxAttempts = 6) {
  let result = await fn();
  let attempt = 0;
  while (result.status === 429 && attempt < maxAttempts) {
    attempt += 1;
    console.log(`  ⏳ ${tag || 'auth'}: rate limited (429), waiting 65s [${attempt}/${maxAttempts}]`);
    await sleep(65_000);
    result = await fn();
  }
  return result;
}

const pad = (value, width) => String(value).padStart(width, '0').slice(-width);

/** Mock-valid identifier digits: 11-digit NIN, 11-digit BVN, 10-digit phone/account. */
export function mockIdentifiers(tag = 1) {
  const ts = pad(Date.now() % 1_000_000, 6);
  const t = pad(tag, 1);
  return {
    nin: `77${ts}${t}00`,
    bvn: `88${ts}${t}00`,
    phone: `080${pad((Date.now() % 10_000_000), 7).slice(-4)}${pad(tag, 2)}`,
    accountNumber: `012${ts}${t}`,
    ts,
    tag: t,
  };
}

/**
 * Usernames are constrained to /^[a-z0-9_-]{3,20}$/ server-side, and a human-readable
 * prefix plus a unique suffix easily exceeds 20 characters — so trim the prefix, never
 * the suffix, which is what makes the account name unique per run.
 */
function makeUsername(prefix, tag, ts) {
  const suffix = `_${tag}_${ts}`;
  const room = 20 - suffix.length;
  const head = prefix.replace(/[^a-z0-9_-]/gi, '').toLowerCase().slice(0, Math.max(room, 1)) || 'e2e';
  return `${head}${suffix}`;
}

export function specFor(tag, { baseUrl, password = DEFAULT_PASSWORD, prefix = 'e2e' } = {}) {
  const ids = mockIdentifiers(tag);
  return {
    ...ids,
    baseUrl,
    password,
    email: `${prefix}-${ids.tag}-${ids.ts}@test.payguard.local`,
    username: makeUsername(prefix, ids.tag, ids.ts),
    deviceId: `${prefix}-device-${ids.tag}-${ids.ts}`,
    bankName: 'GTBank',
  };
}

export async function login({ baseUrl, login, password, deviceId }) {
  const res = await withAuthBackoff(
    () => api(baseUrl, '/api/v1/auth/login', {
      method: 'POST',
      body: { login, password, ...(deviceId ? { deviceId } : {}) },
    }),
    `login ${login}`,
  );
  return { ...res, token: res.data?.accessToken ?? null };
}

/**
 * Walks the full registration flow and returns a usable session. Throws on the first step
 * that does not return what the next step needs, so a failure names the step.
 *
 * @param {object} spec - from specFor(); must carry baseUrl, nin, email, phone, username, password, deviceId
 */
export async function provisionUser(spec) {
  const { baseUrl, nin, email, phone, username, password, deviceId, bvn, accountNumber, bankName = 'GTBank' } = spec;

  const reg = await withAuthBackoff(
    () => api(baseUrl, '/api/v1/auth/register', {
      method: 'POST',
      body: { nin, deviceId, consentToNinVerification: true, contractVersion: CONTRACT_VERSION },
    }),
    `register ${email}`,
  );
  const registrationToken = reg.data?.registrationToken;
  if (!registrationToken) {
    throw new Error(`register failed for ${email}: HTTP ${reg.status} ${reg.raw.slice(0, 200)}`);
  }

  const setEmail = await withAuthBackoff(
    () => api(baseUrl, '/api/v1/auth/set-email', { method: 'POST', body: { registrationToken, email } }),
    `set-email ${email}`,
  );
  if (!setEmail.ok) throw new Error(`set-email failed for ${email}: HTTP ${setEmail.status} ${setEmail.raw.slice(0, 200)}`);

  const verifyEmail = await withAuthBackoff(
    () => api(baseUrl, '/api/v1/auth/verify-email', { method: 'POST', body: { email, otp: MOCK_OTP } }),
    `verify-email ${email}`,
  );
  if (!verifyEmail.ok) throw new Error(`verify-email failed for ${email}: HTTP ${verifyEmail.status} ${verifyEmail.raw.slice(0, 200)}`);

  const setPhone = await withAuthBackoff(
    () => api(baseUrl, '/api/v1/auth/set-phone', { method: 'POST', body: { registrationToken, phone } }),
    `set-phone ${email}`,
  );
  if (!setPhone.ok) throw new Error(`set-phone failed for ${email}: HTTP ${setPhone.status} ${setPhone.raw.slice(0, 200)}`);

  const verifyPhone = await withAuthBackoff(
    () => api(baseUrl, '/api/v1/auth/verify-phone', { method: 'POST', body: { phone, otp: MOCK_OTP } }),
    `verify-phone ${email}`,
  );
  if (!verifyPhone.ok) throw new Error(`verify-phone failed for ${email}: HTTP ${verifyPhone.status} ${verifyPhone.raw.slice(0, 200)}`);

  const creds = await withAuthBackoff(
    () => api(baseUrl, '/api/v1/auth/setup-credentials', {
      method: 'POST',
      body: { registrationToken, password, username, deviceId },
    }),
    `setup-credentials ${email}`,
  );
  const jwt = creds.data?.accessToken;
  if (!creds.ok || !jwt) {
    throw new Error(`setup-credentials failed for ${email}: HTTP ${creds.status} ${creds.raw.slice(0, 200)}`);
  }

  // KYC — this is what mints the escrow identity (roadmap §0.1), so it is not optional
  // for any flow that creates or redeems a payment link.
  const verifyBvn = await api(baseUrl, '/api/v1/kyc/verify-bvn', {
    method: 'POST', token: jwt, body: { bvnNumber: bvn, consentToBvnVerification: true },
  });
  if (!verifyBvn.ok) throw new Error(`verify-bvn failed for ${email}: HTTP ${verifyBvn.status} ${verifyBvn.raw.slice(0, 200)}`);

  const bank = await api(baseUrl, '/api/v1/kyc/bank-account', {
    method: 'POST', token: jwt,
    body: { bankName, accountNumber, consentToBankVerification: true },
  });
  if (!bank.ok) throw new Error(`bank-account failed for ${email}: HTTP ${bank.status} ${bank.raw.slice(0, 200)}`);

  // Log in the way the app does — device-bound — so subsequent calls carry a real session.
  const session = await login({ baseUrl, login: email, password, deviceId });
  if (!session.ok || !session.token) {
    throw new Error(`login failed for ${email}: HTTP ${session.status} ${session.raw.slice(0, 200)}`);
  }

  const profile = await api(baseUrl, '/api/v1/auth/profile', { token: session.token });
  const account = {
    ...spec,
    login: email,
    token: session.token,
    refreshToken: session.data?.refreshToken ?? null,
    userId: session.data?.userId ?? profile.data?.id ?? null,
    escrowId: profile.data?.escrowId ?? profile.data?.buyerEscrowId ?? null,
    profile: profile.data,
  };
  if (account.userId) tracked.set(account.userId, account.login);
  return account;
}

/**
 * Use an env-provided account when the caller supplied one (CI can pre-seed), otherwise
 * provision a fresh one. Keeps the suites runnable both ways.
 */
export async function provisionOrLogin(tag, { baseUrl, envLogin, envPassword, envDeviceId, password, prefix } = {}) {
  if (envLogin) {
    const session = await login({ baseUrl, login: envLogin, password: envPassword ?? password, deviceId: envDeviceId });
    if (!session.ok || !session.token) {
      throw new Error(`login failed for ${envLogin}: HTTP ${session.status} ${session.raw.slice(0, 200)}`);
    }
    const profile = await api(baseUrl, '/api/v1/auth/profile', { token: session.token });
    return {
      login: envLogin,
      password: envPassword ?? password,
      deviceId: envDeviceId,
      token: session.token,
      escrowId: profile.data?.escrowId ?? profile.data?.buyerEscrowId ?? null,
      profile: profile.data,
      provisioned: false,
    };
  }
  const spec = specFor(tag, { baseUrl, password, prefix });
  return { ...(await provisionUser(spec)), provisioned: true };
}

// ── Admin side (cleanup + escrow id lookup) ─────────────────────────────────

/**
 * Accounts provisioned in this process, keyed by user id. A suite that aborts (a failed
 * check calls process.exit) skips its normal cleanup, and an abandoned account is exactly
 * the kind of garbage that makes the next run's rate limits and searches confusing — so
 * the ids are tracked and removed from an exit hook too.
 */
const tracked = new Map();
let cleanupContext = null;
let exitHookInstalled = false;

/**
 * Register the admin credentials an abort-time cleanup needs. Best-effort: the hook uses a
 * synchronous curl because nothing async can be awaited from process.exit.
 */
export function installExitCleanup({ adminUrl, adminToken }) {
  cleanupContext = { adminUrl, adminToken };
  if (exitHookInstalled) return;
  exitHookInstalled = true;
  process.on('exit', () => {
    if (!cleanupContext || tracked.size === 0) return;
    console.log(`\n  ! run aborted with ${tracked.size} provisioned account(s) — cleaning up`);
    for (const [userId, email] of tracked) {
      try {
        execSync(
          `curl -s -o /dev/null -w "%{http_code}" -X DELETE ` +
          `"${cleanupContext.adminUrl}/api/v1/admin/users/${userId}" ` +
          `-H "Authorization: Bearer ${cleanupContext.adminToken}" ` +
          `-H "Content-Type: application/json" -d "{\\"reason\\":\\"e2e abort cleanup\\"}"`,
          { stdio: 'inherit' },
        );
        console.log(`    removed ${email}`);
      } catch {
        console.log(`    could not remove ${email} (delete it manually)`);
      }
    }
  });
}

export async function adminLogin({ adminUrl, login: adminUser, password }) {
  const res = await api(adminUrl, '/api/v1/admin/auth/login', {
    method: 'POST',
    body: { login: adminUser, password },
  });
  if (!res.ok || !res.data?.accessToken) {
    throw new Error(`admin login failed: HTTP ${res.status} ${res.raw.slice(0, 200)}`);
  }
  const token = res.data.accessToken;

  // A freshly bootstrapped admin carries mustChangePassword=true, which makes
  // MustChangePasswordFilter 403 every authed admin call. This harness cannot do the
  // interactive rotation, so in dev clear the flag and re-login. Against a real
  // deployment, rotate the password through the normal flow and pass ADMIN_PASSWORD.
  const probe = await api(adminUrl, '/api/v1/admin/users?pageSize=1', { token });
  if (probe.status !== 403) return token;

  console.warn('  ! mustChangePassword gate hit — clearing the flag via psql (dev databases only)');
  try {
    execSync(
      'docker exec payguard-postgres psql -U payguard -d payguard -c ' +
      '"UPDATE identity.\\"AspNetUsers\\" SET \\"MustChangePassword\\" = FALSE WHERE \\"Email\\" = \'admin@payguard.com\';"',
      { stdio: 'inherit' },
    );
  } catch {
    throw new Error('admin must change password, and the dev database was not reachable to clear the flag');
  }
  const retry = await api(adminUrl, '/api/v1/admin/auth/login', {
    method: 'POST',
    body: { login: adminUser, password },
  });
  if (!retry.ok || !retry.data?.accessToken) {
    throw new Error(`admin re-login after clearing the flag failed: HTTP ${retry.status}`);
  }
  return retry.data.accessToken;
}

export async function findUser({ adminUrl, adminToken, email }) {
  const res = await api(adminUrl, `/api/v1/admin/users?search=${encodeURIComponent(email)}&pageSize=5`, {
    token: adminToken,
  });
  const user = (res.data?.items || []).find(
    (item) => (item.email || '').toLowerCase() === email.toLowerCase(),
  );
  return { status: res.status, userId: user?.id, escrowId: user?.escrowId };
}

/**
 * Delete a provisioned user through the audited admin endpoint. Best-effort: cleanup must
 * never turn a green run red, but it is reported so a leak is visible.
 */
export async function deleteUsers({ adminUrl, adminToken, users, reason = 'e2e cleanup' }) {
  let removed = 0;
  for (const user of users) {
    if (!user?.provisioned) continue;
    try {
      const found = await findUser({ adminUrl, adminToken, email: user.login });
      if (!found.userId) {
        console.log(`  cleanup: ${user.login} -> not found (already gone)`);
        continue;
      }
      const res = await api(adminUrl, `/api/v1/admin/users/${found.userId}`, {
        method: 'DELETE', token: adminToken, body: { reason },
      });
      console.log(`  cleanup: ${user.login} -> HTTP ${res.status}`);
      if (res.ok) {
        removed += 1;
        tracked.delete(found.userId);
      }
    } catch (error) {
      console.log(`  cleanup: ${user.login} -> failed (${error.message})`);
    }
  }
  return removed;
}
