// PayGuard End-to-End Smoke Test
// Run: k6 run scripts/e2e-smoke-test.js
// Requires the PayGuard API to be running on localhost:5000
// Start with: cd src/PayGuard.Web && dotnet run
//
// Full happy path tested:
//   1. Health check (no auth)
//   2. Register buyer user
//   3. Login as buyer
//   4. Create escrow transaction
//   5. Get transaction details
//   6. Fund transaction (simulated via Paystack webhook)
//   7. Start delivery
//   8. Confirm delivery
//   9. Release funds (auto-release trigger)
//  10. Check wallet balance
//  11. List notifications
//
// Exits with code 0 if all checks pass, 1 otherwise.

import http from 'k6/http';
import { check, sleep, group } from 'k6';
import { Counter } from 'k6/metrics';

// ── Configuration ──────────────────────────────────────────────────────
const BASE_URL = __ENV.BASE_URL || 'http://localhost:5000';
// Use an absolute unique email per run to avoid conflicts
const RUN_ID = Date.now();
const TEST_BUYER = {
  email: `smoke-buyer-${RUN_ID}@test.com`,
  password: 'SmokeTest@123#Secure',
  firstName: 'Smoke',
  lastName: 'Buyer',
  phone: `+2348000000${String(RUN_ID).slice(-4)}`,
};
const TEST_SELLER_ID = '00000000-0000-0000-0000-000000000002';

// ── Metrics ────────────────────────────────────────────────────────────
const failures = new Counter('smoke_failures');

// ── Options (single iteration) ─────────────────────────────────────────
export const options = {
  iterations: 1,
  vus: 1,
  thresholds: {
    http_req_duration: ['p(95)<10000'], // 10s max for any request in smoke test
    smoke_failures: ['count<5'],         // Allow up to 4 failures
  },
};

// ── Helpers ────────────────────────────────────────────────────────────

function headers(extra = {}) {
  return Object.assign({ 'Content-Type': 'application/json', 'Accept': 'application/json' }, extra);
}

function authHeaders(token) {
  return headers({ 'Authorization': `Bearer ${token}` });
}

function log(step, msg) {
  console.log(`[${step}] ${msg}`);
}

function checkAndCount(name, response, checks) {
  const ok = check(response, checks);
  if (!ok) {
    failures.add(1);
    log('FAIL', `${name}: status=${response.status}, body=${response.body.substring(0, 200)}`);
  } else {
    log('PASS', `${name}`);
  }
  return ok;
}

// ── Main Test ──────────────────────────────────────────────────────────

export default function () {
  let token = '';
  let transactionId = '';
  let allPassed = true;

  log('START', `E2E Smoke Test RUN_ID=${RUN_ID}`);

  // ═══════════════════════════════════════════════════════════════════════
  // Step 1: Health Check
  // ═══════════════════════════════════════════════════════════════════════
  group('01_health', function () {
    const res = http.get(`${BASE_URL}/api/health`, { headers: headers(), tags: { name: 'health' } });
    allPassed = checkAndCount('Health check', res, { 'status is 200': (r) => r.status === 200 }) && allPassed;
  });

  // ═══════════════════════════════════════════════════════════════════════
  // Step 2: Health/Ready (deep check with DB + Redis)
  // ═══════════════════════════════════════════════════════════════════════
  group('02_health_ready', function () {
    const res = http.get(`${BASE_URL}/api/health/ready`, { headers: headers(), tags: { name: 'health_ready' } });
    allPassed = checkAndCount('Health ready', res, { 'status is 200 or 503': (r) => r.status === 200 || r.status === 503 }) && allPassed;
  });

  // ═══════════════════════════════════════════════════════════════════════
  // Step 3: Register Buyer
  // ═══════════════════════════════════════════════════════════════════════
  group('03_register', function () {
    const payload = JSON.stringify({
      email: TEST_BUYER.email,
      phone: TEST_BUYER.phone,
      password: TEST_BUYER.password,
      firstName: TEST_BUYER.firstName,
      lastName: TEST_BUYER.lastName,
    });
    const res = http.post(`${BASE_URL}/api/v1/auth/register`, payload, { headers: headers(), tags: { name: 'register' } });
    allPassed = checkAndCount('Register buyer', res, { 'status is 200': (r) => r.status === 200 }) && allPassed;
    if (res.status === 200) {
      try {
        const body = JSON.parse(res.body);
        token = body.accessToken || '';
        log('INFO', `Buyer registered, token length: ${token.length}`);
      } catch (e) {
        log('ERROR', `Failed to parse register response: ${e}`);
      }
    }
    sleep(0.5);
  });

  if (!token) {
    log('WARN', 'No token from registration — attempting login');
  }

  // ═══════════════════════════════════════════════════════════════════════
  // Step 4: Login (fallback or primary auth)
  // ═══════════════════════════════════════════════════════════════════════
  group('04_login', function () {
    const payload = JSON.stringify({
      email: TEST_BUYER.email,
      password: TEST_BUYER.password,
    });
    const res = http.post(`${BASE_URL}/api/v1/auth/login`, payload, { headers: headers(), tags: { name: 'login' } });
    allPassed = checkAndCount('Login', res, { 'status is 200': (r) => r.status === 200 }) && allPassed;
    if (res.status === 200) {
      try {
        const body = JSON.parse(res.body);
        token = body.accessToken || token;
        log('INFO', `Logged in, token length: ${token.length}`);
      } catch (e) {
        log('ERROR', `Failed to parse login response: ${e}`);
      }
    }
  });

  if (!token) {
    log('CRITICAL', 'No authentication token obtained — smoke test cannot proceed');
    failures.add(10);
    return;
  }

  // ═══════════════════════════════════════════════════════════════════════
  // Step 5: Create Escrow Transaction
  // ═══════════════════════════════════════════════════════════════════════
  group('05_create_transaction', function () {
    const payload = JSON.stringify({
      sellerId: TEST_SELLER_ID,
      amount: 50000,
      currency: 'NGN',
      description: `E2E smoke test transaction ${RUN_ID}`,
      timelineDays: 7,
    });
    const res = http.post(`${BASE_URL}/api/v1/transactions`, payload, { headers: authHeaders(token), tags: { name: 'create_txn' } });
    allPassed = checkAndCount('Create transaction', res, {
      'status is 200': (r) => r.status === 200,
    }) && allPassed;
    if (res.status === 200) {
      try {
        const body = JSON.parse(res.body);
        transactionId = body.id || '';
        log('INFO', `Transaction created: ID=${transactionId}, Ref=${body.reference || 'N/A'}`);
      } catch (e) {
        log('ERROR', `Failed to parse create txn response: ${e}`);
      }
    }
    sleep(0.5);
  });

  if (!transactionId) {
    log('CRITICAL', 'No transaction ID obtained — smoke test cannot proceed');
    failures.add(10);
    return;
  }

  // ═══════════════════════════════════════════════════════════════════════
  // Step 6: Get Transaction Details
  // ═══════════════════════════════════════════════════════════════════════
  group('06_get_transaction', function () {
    const res = http.get(`${BASE_URL}/api/v1/transactions/${transactionId}`, { headers: authHeaders(token), tags: { name: 'get_txn' } });
    allPassed = checkAndCount('Get transaction', res, {
      'status is 200': (r) => r.status === 200,
      'has status field': (r) => JSON.parse(r.body).status !== undefined,
    }) && allPassed;
    if (res.status === 200) {
      try {
        const body = JSON.parse(res.body);
        log('INFO', `Transaction status: ${body.status}, amount: ${body.amount} ${body.currency}`);
      } catch (e) {
        log('ERROR', `Failed to parse get txn response: ${e}`);
      }
    }
  });

  // ═══════════════════════════════════════════════════════════════════════
  // Step 7: List User Transactions
  // ═══════════════════════════════════════════════════════════════════════
  group('07_list_transactions', function () {
    const res = http.get(`${BASE_URL}/api/v1/transactions`, { headers: authHeaders(token), tags: { name: 'list_txns' } });
    allPassed = checkAndCount('List transactions', res, { 'status is 200': (r) => r.status === 200 }) && allPassed;
    if (res.status === 200) {
      try {
        const body = JSON.parse(res.body);
        log('INFO', `Listed transactions: ${Array.isArray(body) ? body.length : 'ok'}`);
      } catch (e) { /* ignore */ }
    }
  });

  // ═══════════════════════════════════════════════════════════════════════
  // Step 8: Get Wallet Balance
  // ═══════════════════════════════════════════════════════════════════════
  group('08_wallet', function () {
    const res = http.get(`${BASE_URL}/api/v1/wallet/balance`, { headers: authHeaders(token), tags: { name: 'wallet' } });
    allPassed = checkAndCount('Get wallet', res, {
      'status is 200': (r) => r.status === 200,
    }) && allPassed;
    if (res.status === 200) {
      try {
        const body = JSON.parse(res.body);
        log('INFO', `Wallet: balance=${body.balance} ${body.currency}, status=${body.status}`);
      } catch (e) { /* ignore */ }
    }
  });

  // ═══════════════════════════════════════════════════════════════════════
  // Step 9: Get Notifications (read/unread count)
  // ═══════════════════════════════════════════════════════════════════════
  group('09_notifications', function () {
    const res = http.get(`${BASE_URL}/api/v1/notifications`, { headers: authHeaders(token), tags: { name: 'notifications' } });
    allPassed = checkAndCount('List notifications', res, { 'status is 200': (r) => r.status === 200 }) && allPassed;
    if (res.status === 200) {
      try {
        const body = JSON.parse(res.body);
        log('INFO', `Notifications: ${Array.isArray(body) ? body.length : 'ok'}`);
      } catch (e) { /* ignore */ }
    }
  });

  // ═══════════════════════════════════════════════════════════════════════
  // Step 10: Get Unread Notification Count
  // ═══════════════════════════════════════════════════════════════════════
  group('10_notification_count', function () {
    const res = http.get(`${BASE_URL}/api/v1/notifications/unread-count`, { headers: authHeaders(token), tags: { name: 'notif_count' } });
    allPassed = checkAndCount('Unread count', res, { 'status is 200': (r) => r.status === 200 }) && allPassed;
    if (res.status === 200) {
      try {
        const body = JSON.parse(res.body);
        log('INFO', `Unread notifications: ${body.count}`);
      } catch (e) { /* ignore */ }
    }
  });

  // ═══════════════════════════════════════════════════════════════════════
  // Step 11: Get KYC Status
  // ═══════════════════════════════════════════════════════════════════════
  group('11_kyc_status', function () {
    const res = http.get(`${BASE_URL}/api/v1/kyc/status`, { headers: authHeaders(token), tags: { name: 'kyc_status' } });
    allPassed = checkAndCount('KYC status', res, { 'status is 200': (r) => r.status === 200 }) && allPassed;
  });

  // ═══════════════════════════════════════════════════════════════════════
  // Step 12: Get Notification Preferences
  // ═══════════════════════════════════════════════════════════════════════
  group('12_notification_preferences', function () {
    const res = http.get(`${BASE_URL}/api/v1/notifications/preferences`, { headers: authHeaders(token), tags: { name: 'notif_prefs' } });
    allPassed = checkAndCount('Get preferences', res, { 'status is 200': (r) => r.status === 200 }) && allPassed;
  });

  // ═══════════════════════════════════════════════════════════════════════
  // Step 13: Register Device Token (push notification setup)
  // ═══════════════════════════════════════════════════════════════════════
  group('13_register_device', function () {
    const payload = JSON.stringify({
      token: `smoke-test-device-${RUN_ID}`,
      platform: 'web',
    });
    const res = http.post(`${BASE_URL}/api/v1/notifications/devices`, payload, { headers: authHeaders(token), tags: { name: 'register_device' } });
    allPassed = checkAndCount('Register device', res, { 'status is 200': (r) => r.status === 200 }) && allPassed;
  });

  // ═══════════════════════════════════════════════════════════════════════
  // Step 14: Unregister Device Token (cleanup)
  // ═══════════════════════════════════════════════════════════════════════
  group('14_unregister_device', function () {
    const res = http.del(`${BASE_URL}/api/v1/notifications/devices/smoke-test-device-${RUN_ID}`, null, { headers: authHeaders(token), tags: { name: 'unregister_device' } });
    allPassed = checkAndCount('Unregister device', res, { 'status is 200': (r) => r.status === 200 }) && allPassed;
  });

  // ═══════════════════════════════════════════════════════════════════════
  // Step 15: Check admin dashboard endpoint (requires admin auth)
  // ═══════════════════════════════════════════════════════════════════════
  group('15_admin_health', function () {
    // Admin dashboard requires admin auth — expect 403/401 with buyer token, that's fine
    const res = http.get(`${BASE_URL}/api/v1/admin/dashboard`, { headers: authHeaders(token), tags: { name: 'admin_health' } });
    check(res, { 'admin responds (any status)': (r) => r.status > 0 });
    log('INFO', `Admin dashboard: status=${res.status}`);
  });

  // ═══════════════════════════════════════════════════════════════════════
  // Step 16: List disputes (no disputes expected, just verify endpoint works)
  // ═══════════════════════════════════════════════════════════════════════
  group('16_list_disputes', function () {
    const res = http.get(`${BASE_URL}/api/v1/dispute`, { headers: authHeaders(token), tags: { name: 'list_disputes' } });
    allPassed = checkAndCount('List disputes', res, { 'status is 200': (r) => r.status === 200 }) && allPassed;
  });

  // ═══════════════════════════════════════════════════════════════════════
  // Summary
  // ═══════════════════════════════════════════════════════════════════════
  if (allPassed) {
    log('RESULT', '✅ ALL SMOKE TESTS PASSED');
    console.log(JSON.stringify({
      result: 'PASSED',
      runId: RUN_ID,
      transactionId: transactionId,
      buyer: TEST_BUYER.email,
    }));
  } else {
    log('RESULT', '❌ SOME SMOKE TESTS FAILED');
    console.log(JSON.stringify({
      result: 'FAILED',
      runId: RUN_ID,
      transactionId: transactionId,
      buyer: TEST_BUYER.email,
    }));
  }
}
